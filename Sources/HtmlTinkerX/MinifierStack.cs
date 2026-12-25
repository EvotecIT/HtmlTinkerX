using System;
using System.Collections.Generic;
using System.Linq;
using Acornima;
using Acornima.Ast;
using NUglify.Html;

namespace HtmlTinkerX;

/// <summary>
/// Works out how much stack NUglify needs. It calls itself for each nested function, branch, operator and CSS block, so a
/// script of a few kilobytes can overflow an ordinary thread.
/// </summary>
internal static class MinifierStack {
    /// <summary>The source nests too deeply to be minified.</summary>
    internal const int TooDeep = -1;

    // A script this short cannot nest deeply enough to matter.
    private const int ShortScript = 200;
    private const int DepthOnCallingThread = 50;
    private const int MaximumScriptDepth = 1000;
    // Up to 4 KB was measured for each level, and 1 KB for each pair of parentheses.
    private const int ScriptStack = 16 * 1024 * 1024;
    // A script that cannot be parsed can only be judged by its length. Less than 1.5 KB was measured for each character.
    private const int MaximumUnreadableScript = 16 * 1024;
    private const int StackPerCharacter = 2048;
    // CSS was measured to need less than 1.5 KB for each open bracket.
    private const int BracketsOnCallingThread = 100;
    private const int MaximumBrackets = 100000;
    // The time to write indented CSS grows steeply with its depth.
    private const int MaximumStyleDepth = 256;
    private const int StackPerBracket = 2048;

    /// <summary>Stack for a script or JSON, zero for the calling thread, or <see cref="TooDeep"/>.</summary>
    internal static int ForScript(string script) {
        if (script.Length <= ShortScript) return 0;
        try {
            // JSON is only valid as an expression.
            int? depth = MeasureScript(script) ?? MeasureScript("(" + script + "\n)");
            if (depth == null) {
                return script.Length <= MaximumUnreadableScript ? StackGuard.BaseStack + script.Length * StackPerCharacter : TooDeep;
            }

            if (depth > MaximumScriptDepth) return TooDeep;
            return depth <= DepthOnCallingThread ? 0 : ScriptStack;
        } catch (InsufficientExecutionStackException) {
            return TooDeep;
        }
    }

    /// <summary>Stack for CSS, zero for the calling thread, or <see cref="TooDeep"/>.</summary>
    internal static int ForStyle(string css) {
        int brackets = 0;
        int open = 0;
        foreach (char character in css) {
            if (character is '{' or '(' or '[') {
                brackets++;
                // Brackets in strings make this inexact, so the stack does not depend on it.
                if (++open > MaximumStyleDepth) return TooDeep;
            } else if ((character is '}' or ')' or ']') && open > 0) {
                open--;
            }
        }

        if (brackets > MaximumBrackets) return TooDeep;
        return brackets <= BracketsOnCallingThread ? 0 : StackGuard.BaseStack + brackets * StackPerBracket;
    }

    /// <summary>
    /// Stack for everything embedded in a document. Turns off the minification of scripts or styles when one of them nests
    /// too deeply.
    /// </summary>
    internal static int ForDocument(HtmlNode document, HtmlSettings settings) {
        int stack = 0;
        foreach (HtmlElement element in document.FindAllDescendants().OfType<HtmlElement>()) {
            bool isScript = string.Equals(element.Name, "script", StringComparison.OrdinalIgnoreCase);
            if (isScript || string.Equals(element.Name, "style", StringComparison.OrdinalIgnoreCase)) {
                for (HtmlNode? child = element.FirstChild; child != null; child = child.NextSibling) {
                    if (child is not HtmlTextBase text) continue;
                    if (isScript && settings.MinifyJs && IsMinifiedScriptType(element)) Add(ForScript(text.Slice.ToString()), isScript: true);
                    if (!isScript && settings.MinifyCss) Add(ForStyle(text.Slice.ToString()), isScript: false);
                }
            }

            if (element.Attributes == null) continue;
            foreach (HtmlAttribute attribute in element.Attributes) {
                if (attribute.Value == null || attribute.Value.Length <= BracketsOnCallingThread) continue;
                if (string.Equals(attribute.Name, "style", StringComparison.OrdinalIgnoreCase)) {
                    if (settings.MinifyCssAttributes) Add(ForStyle(attribute.Value), isScript: false);
                } else if (settings.MinifyJsAttributes && (attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                    || attribute.Value.TrimStart().StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))) {
                    Add(ForScript(attribute.Value), isScript: true);
                }
            }
        }

        return stack;

        void Add(int needed, bool isScript) {
            if (needed != TooDeep) {
                stack = Math.Max(stack, needed);
            } else if (isScript) {
                settings.MinifyJs = settings.MinifyJsAttributes = false;
                LoggingMessages.Logger.WriteWarning("A script in the page nests too deeply to be minified. The scripts of the page are left unchanged.");
            } else {
                settings.MinifyCss = settings.MinifyCssAttributes = false;
                LoggingMessages.Logger.WriteWarning("A style in the page has too many or too deeply nested blocks to be minified. The styles of the page are left unchanged.");
            }
        }
    }

    // NUglify leaves templates, modules and other types alone. This accepts at least every type that it minifies.
    private static bool IsMinifiedScriptType(HtmlElement script) {
        string? type = script.Attributes?.FirstOrDefault(static attribute => string.Equals(attribute.Name, "type", StringComparison.OrdinalIgnoreCase))?.Value;
        return string.IsNullOrWhiteSpace(type)
            || new[] { "javascript", "ecmascript", "jscript", "json" }.Any(name => type!.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    // The syntax tree has no parentheses, so open brackets are counted as well. Returns null for invalid syntax.
    private static int? MeasureScript(string script) {
        int open = 0;
        int depth = 0;
        ParserOptions options = new() {
            OnToken = (in Token token) => {
                if (token.Kind != TokenKind.Punctuator || token.Value is not string value) return;
                if (value is "(" or "[" or "{" or "${") depth = Math.Max(depth, ++open);
                if (value is ")" or "]" or "}") open--;
            }
        };
        Node root;
        try {
            root = new Parser(options).ParseScript(script);
        } catch (ParseErrorException) {
            return null;
        }

        Stack<(Node Node, int Depth)> pending = new();
        pending.Push((root, 1));
        while (pending.Count > 0) {
            (Node node, int level) = pending.Pop();
            depth = Math.Max(depth, level);
            foreach (Node? child in node.ChildNodes) {
                if (child != null) pending.Push((child, level + 1));
            }
        }

        return depth;
    }
}
