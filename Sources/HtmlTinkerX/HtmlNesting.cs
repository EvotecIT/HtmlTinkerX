using System;
using System.Collections.Generic;

namespace HtmlTinkerX;

/// <summary>
/// Recognizes markup whose elements nest too deeply for a parser that calls itself once per level. Such a parser
/// overflows the stack, which ends the process and cannot be caught.
/// </summary>
internal static class HtmlNesting {
    // A thread-pool thread overflows at roughly 1,500 levels. Browsers and AngleSharp stop nesting at about 512.
    internal const int MaximumDepth = 256;

    // Elements without content, and elements whose end tag is often left out because the next one closes them.
    private static readonly HashSet<string> Uncounted = new(StringComparer.OrdinalIgnoreCase) {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr",
        "p", "li", "dt", "dd", "tr", "td", "th", "thead", "tbody", "tfoot", "option", "optgroup", "colgroup"
    };

    /// <summary>
    /// Whether more than <see cref="MaximumDepth"/> elements can be open at once. Reads the markup once without building
    /// a tree. Tags left open count as nested, so markup with very many of them is reported as well.
    /// </summary>
    internal static bool IsTooDeep(string html) {
        int depth = 0;
        // An end tag only closes an element of its own name, so stray end tags cannot hide the nesting.
        Dictionary<string, int> open = new(StringComparer.OrdinalIgnoreCase);
        for (int position = html.IndexOf('<'); position >= 0 && position < html.Length - 1; position = html.IndexOf('<', position)) {
            if (string.CompareOrdinal(html, position, "<!--", 0, 4) == 0) {
                int end = html.IndexOf("-->", position + 4, StringComparison.Ordinal);
                if (end < 0) return false;
                position = end + 3;
                continue;
            }

            bool closing = html[position + 1] == '/';
            int start = position + (closing ? 2 : 1);
            int nameEnd = start;
            while (nameEnd < html.Length && html[nameEnd] is not ('>' or '/' or ' ' or '\t' or '\r' or '\n' or '\f')) nameEnd++;
            if (nameEnd == start || !IsLetter(html[start])) {
                position++;
                continue;
            }

            int tagEnd = FindTagEnd(html, nameEnd);
            if (tagEnd < 0) return false;
            string name = html.Substring(start, nameEnd - start);
            position = tagEnd + 1;
            if (Uncounted.Contains(name)) continue;
            open.TryGetValue(name, out int count);
            if (closing) {
                if (count > 0) {
                    open[name] = count - 1;
                    depth--;
                }

                continue;
            }

            if (IsRawText(name)) {
                // Markup inside a script is text. NUglify nests the tags inside textarea and title, so those are counted.
                position = html.IndexOf("</" + name, position, StringComparison.OrdinalIgnoreCase);
                if (position < 0) return false;
                position = html.IndexOf('>', position);
                if (position < 0) return false;
                continue;
            }

            if (html[tagEnd - 1] == '/') continue;
            open[name] = count + 1;
            if (++depth > MaximumDepth) return true;
        }

        return false;
    }

    private static bool IsRawText(string name) =>
        name.Equals("script", StringComparison.OrdinalIgnoreCase) || name.Equals("style", StringComparison.OrdinalIgnoreCase);

    private static bool IsLetter(char value) => value is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static int FindTagEnd(string html, int position) {
        char quote = '\0';
        for (int i = position; i < html.Length; i++) {
            char value = html[i];
            if (quote != '\0') {
                if (value == quote) quote = '\0';
            } else if (value == '>') {
                return i;
            } else if (value is '"' or '\'' && IsAfterEqualsSign(html, i)) {
                quote = value;
            }
        }

        return -1;
    }

    // Only a quote that starts an attribute value hides a ">".
    private static bool IsAfterEqualsSign(string html, int position) {
        int previous = position - 1;
        while (previous > 0 && html[previous] is ' ' or '\t' or '\r' or '\n') previous--;
        return html[previous] == '=';
    }
}
