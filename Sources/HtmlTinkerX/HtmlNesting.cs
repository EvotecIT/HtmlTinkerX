using System.Collections.Generic;
using NUglify.Html;

namespace HtmlTinkerX;

/// <summary>
/// Recognizes markup that nests too deeply for NUglify. Its parser copes with any depth, but its minifier and writers call
/// themselves once per level. They would overflow the stack, which ends the process and cannot be caught.
/// </summary>
internal static class HtmlNesting {
    // A thread-pool thread overflows at roughly 1,500 levels. Browsers and AngleSharp stop nesting at about 512.
    internal const int MaximumDepth = 256;

    /// <summary>Whether NUglify nests the markup too deeply when it reads it with these settings.</summary>
    internal static bool IsTooDeep(string html, HtmlSettings settings) {
        // Every level needs a tag, so small markup is not parsed for this.
        int tags = 0;
        for (int position = html.IndexOf('<'); position >= 0; position = html.IndexOf('<', position + 1)) {
            if (++tags > MaximumDepth) return IsTooDeep(new NUglify.Html.HtmlParser(html, null, settings).Parse());
        }

        return false;
    }

    /// <summary>Whether a tree that NUglify has built is too deep to be minified or written.</summary>
    internal static bool IsTooDeep(HtmlNode root) {
        Stack<(HtmlNode Node, int Depth)> open = new();
        open.Push((root, 0));
        while (open.Count > 0) {
            (HtmlNode node, int depth) = open.Pop();
            // The parser can add html, head and body itself.
            if (depth > MaximumDepth + 3) return true;
            for (HtmlNode? child = node.FirstChild; child != null; child = child.NextSibling) open.Push((child, depth + 1));
        }

        return false;
    }
}
