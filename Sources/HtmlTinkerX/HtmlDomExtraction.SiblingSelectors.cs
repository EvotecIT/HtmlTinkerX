using AngleSharp.Dom;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HtmlTinkerX;

public static partial class HtmlDomExtraction {
    // Records do not always have an element of their own: a title row is followed by a detail row, a dt by its dd.
    // "+ tr .score" reads from the next sibling of the item, and "+ tr + tr .score" from the one after it.
    private static bool IsSiblingSelector(string selector) {
        string text = selector.TrimStart();
        return text.Length > 0 && (text[0] == '+' || text[0] == '~');
    }

    private static readonly char[] CompoundEnd = { ' ', '\t', '\r', '\n', '\f', '+', '>', '~', ',' };

    /// <summary>Elements a field selector matches for one item, below the item or in the siblings that follow it.</summary>
    private static IReadOnlyList<IElement> SelectFieldElements(IElement item, string selector, HtmlDomIndex? index) {
        if (!IsSiblingSelector(selector)) return index?.Select(item, selector) ?? item.QuerySelectorAll(selector).ToArray();

        SplitSiblingSelector(selector, out List<string> siblings, out string descendants);
        // Checked before the siblings are walked, so a mistake is reported even when no item has that sibling.
        foreach (string sibling in siblings) item.Matches(sibling);
        if (descendants.Length > 0) item.Matches(descendants);

        IElement? current = item;
        foreach (string sibling in siblings) {
            current = index != null ? index.GetNextSibling(current) : current.NextElementSibling;
            if (current == null || !(index?.Matches(current, sibling) ?? current.Matches(sibling))) return Array.Empty<IElement>();
        }

        if (descendants.Length == 0) return new[] { current };
        return index?.Select(current, descendants) ?? current.QuerySelectorAll(descendants).ToArray();
    }

    private static void SplitSiblingSelector(string selector, out List<string> siblings, out string descendants) {
        siblings = new List<string>();
        int position = 0;
        while (true) {
            SkipWhitespace(selector, ref position);
            if (position >= selector.Length || selector[position] != '+') break;
            position++;
            SkipWhitespace(selector, ref position);
            int end = FindCompoundEnd(selector, position);
            if (end == position) throw new ArgumentException($"'{selector}' needs an element after '+', for example '+ tr .score'.");
            siblings.Add(selector.Substring(position, end - position));
            position = end;
        }

        descendants = selector.Substring(position).Trim();
        if (siblings.Count == 0 || FindTopLevel(descendants, new[] { ',' }, 0) >= 0
            || (descendants.Length > 0 && Array.IndexOf(new[] { '~', '>' }, descendants[0]) >= 0)) {
            throw new ArgumentException(
                $"'{selector}' can only use '+' to step to the next sibling, followed by one selector inside it, for example '+ tr .score'.");
        }
    }

    private static void SkipWhitespace(string text, ref int position) {
        while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
    }

    private static int FindCompoundEnd(string selector, int start) {
        int end = FindTopLevel(selector, CompoundEnd, start);
        return end < 0 ? selector.Length : end;
    }

    private static int FindTopLevel(string selector, char[] wanted, int start) {
        char quote = '\0';
        int depth = 0;
        for (int position = start; position < selector.Length; position++) {
            char current = selector[position];
            if (current == '\\') {
                position++;
                // A hexadecimal escape has up to six digits and may end with one space: ".\31 a".
                int digits = 0;
                while (digits < 6 && position + digits < selector.Length && Uri.IsHexDigit(selector[position + digits])) digits++;
                if (digits > 0) {
                    position += digits - 1;
                    if (position + 1 < selector.Length && char.IsWhiteSpace(selector[position + 1])) position++;
                }
            } else if (quote != '\0') {
                if (current == quote) quote = '\0';
            } else if (current is '"' or '\'') {
                quote = current;
            } else if (current is '[' or '(') {
                depth++;
            } else if (current is ']' or ')') {
                depth--;
            } else if (depth == 0 && Array.IndexOf(wanted, current) >= 0) {
                return position;
            }
        }

        return -1;
    }
}
