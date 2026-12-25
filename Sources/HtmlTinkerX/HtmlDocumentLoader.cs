using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace HtmlTinkerX;

/// <summary>
/// Parses markup with AngleSharp without risking a stack overflow, which ends the process and cannot be caught.
/// </summary>
/// <remarks>
/// AngleSharp calls itself once for each empty end tag, and for each <c>pre</c> or <c>listing</c> that directly follows
/// another one. It also calls itself for each nested template when it writes HTML.
/// </remarks>
internal static class HtmlDocumentLoader {
    // Ordinary pages stay below this and are parsed on the calling thread.
    private const int MaximumOnCallingThread = 50;
    private const int MaximumRepeats = 25000;
    // Each repeat was measured to need 2 to 4 KB.
    private const int StackPerRepeat = 8192;
    private const int BaseStack = 1024 * 1024;
    // AngleSharp stops nesting ordinary elements at about 512 levels, but not templates.
    private const int MaximumTemplateDepth = 256;

    /// <exception cref="InvalidDataException">The markup repeats these tags more than 25,000 times.</exception>
    internal static IHtmlDocument Parse(AngleSharp.Html.Parser.HtmlParser parser, string html) {
        // Counting the text finds at least as many as there are tags, so nothing has to be known about where markup starts.
        int repeats = Count(html, "</>") + Count(html, "<pre") + Count(html, "<listing");
        if (repeats > MaximumRepeats) {
            throw new InvalidDataException($"The HTML repeats pre, listing or empty end tags more than {MaximumRepeats} times.");
        }

        IHtmlDocument document = repeats <= MaximumOnCallingThread
            ? parser.ParseDocument(html)
            : RunWithStack(() => parser.ParseDocument(html), BaseStack + repeats * StackPerRepeat);
        if (Count(html, "<template") > MaximumTemplateDepth) LimitTemplates(document);
        return document;
    }

    // Empties the templates at the limit. What is nested inside them was never part of the visible page.
    private static void LimitTemplates(IHtmlDocument document) {
        IHtmlTemplateElement[] level = document.QuerySelectorAll("template").OfType<IHtmlTemplateElement>().ToArray();
        for (int depth = 1; level.Length > 0; depth++) {
            if (depth == MaximumTemplateDepth) {
                foreach (IHtmlTemplateElement template in level) {
                    while (template.Content.FirstChild is INode child) template.Content.RemoveChild(child);
                }

                return;
            }

            level = level.SelectMany(static template => template.Content.QuerySelectorAll("template")).OfType<IHtmlTemplateElement>().ToArray();
        }
    }

    private static T RunWithStack<T>(Func<T> action, int stackSize) {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        Thread thread = new(() => {
            try {
                result = action();
            } catch (Exception exception) {
                error = ExceptionDispatchInfo.Capture(exception);
            }
        }, stackSize) { IsBackground = true };
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }

    private static int Count(string html, string text) {
        int count = 0;
        for (int position = html.IndexOf(text, StringComparison.OrdinalIgnoreCase); position >= 0;
            position = html.IndexOf(text, position + text.Length, StringComparison.OrdinalIgnoreCase)) count++;
        return count;
    }
}
