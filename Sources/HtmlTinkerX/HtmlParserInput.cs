using System;
using System.Text;
using System.Text.RegularExpressions;

namespace HtmlTinkerX;

/// <summary>
/// Prepares markup for AngleSharp, which calls itself once for each empty end tag and for each <c>pre</c> that directly
/// follows another one, and again for each nested template when it writes HTML. Thousands of them overflow the stack, which
/// ends the process and cannot be caught.
/// </summary>
internal static class HtmlParserInput {
    // Ordinary pages stay far below this and are passed on as they are.
    private const int MaximumRepeats = 200;

    // The groups are atomic, so a tag is read in one way only. A quote after an equals sign hides a ">".
    private static readonly Regex PreformattedTag = new(@"<(?:pre|listing)(?=[\s/>])(?>(?:[^>=]+|=\s*""[^""]*""|=\s*'[^']*'|=)*)>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    internal static string Prepare(string html) {
        if (HasMany(html, "</>")) html = html.Replace("</>", "</ >");
        if (HasMany(html, "<template")) html = LimitTemplates(html);
        return HasMany(html, "<pre") || HasMany(html, "<listing") ? SeparateMany(html) : html;
    }

    // AngleSharp stops nesting ordinary elements at about 512 levels, but not templates. Those nested too deeply become
    // unknown elements, which stay hidden inside the templates around them.
    private static string LimitTemplates(string html) {
        StringBuilder result = new(html.Length + 1024);
        int copied = 0;
        int depth = 0;
        for (int position = Find(html, "template", 1); position >= 0; position = Find(html, "template", position + 1)) {
            if (html[position - 1] == '/' && position > 1 && html[position - 2] == '<') {
                if (depth > 0 && depth <= MaximumRepeats) depth--;
            } else if (html[position - 1] == '<' && ++depth > MaximumRepeats) {
                depth = MaximumRepeats;
                result.Append(html, copied, position - copied).Append("nested-");
                copied = position;
            }
        }

        return result.Append(html, copied, html.Length - copied).ToString();
    }

    // A newline at the start of a pre element is not part of its content, so it only interrupts the parser.
    private static string SeparateMany(string html) {
        StringBuilder result = new(html.Length + 1024);
        int copied = 0;
        int previousEnd = -1;
        for (Match tag = PreformattedTag.Match(html); tag.Success; tag = tag.NextMatch()) {
            if (tag.Index == previousEnd) {
                result.Append(html, copied, tag.Index - copied).Append('\n');
                copied = tag.Index;
            }

            previousEnd = tag.Index + tag.Length;
        }

        return result.Append(html, copied, html.Length - copied).ToString();
    }

    private static bool HasMany(string html, string text) {
        int count = 0;
        for (int position = Find(html, text, 0); position >= 0; position = Find(html, text, position + 1)) {
            if (++count > MaximumRepeats) return true;
        }

        return false;
    }

    private static int Find(string html, string text, int start) =>
        start >= html.Length ? -1 : html.IndexOf(text, start, StringComparison.OrdinalIgnoreCase);
}
