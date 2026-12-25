using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HtmlTinkerX;

/// <summary>Small text rules shared by the parsers.</summary>
internal static class HtmlTextUtility {
    /// <summary>Turns every run of whitespace into one space and removes it from both ends.</summary>
    internal static string NormalizeWhitespace(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string text = value!.Trim();
        int position = 0;
        while (position < text.Length && (!char.IsWhiteSpace(text[position]) || (text[position] == ' ' && !char.IsWhiteSpace(text[position + 1])))) position++;
        // Most text needs no change and is returned without a copy.
        if (position == text.Length) return text;

        StringBuilder builder = new(text.Length);
        builder.Append(text, 0, position);
        for (; position < text.Length; position++) {
            if (!char.IsWhiteSpace(text[position])) {
                builder.Append(text[position]);
            } else if (builder[builder.Length - 1] != ' ') {
                builder.Append(' ');
            }
        }

        return builder.ToString();
    }

    /// <summary>First value that is not blank, as it was written, or an empty string.</summary>
    internal static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    /// <summary>First value that is not blank, without surrounding whitespace, or an empty string.</summary>
    internal static string FirstNonEmptyTrimmed(params string?[] values) => FirstNonEmpty(values).Trim();

    /// <summary>Script type without parameters such as a character set.</summary>
    internal static string NormalizeScriptType(string? type) => (type ?? string.Empty).Split(';')[0].Trim();

    /// <summary>Line of a text file such as robots.txt without its comment.</summary>
    internal static string StripComment(string line) {
        int index = line.IndexOf('#');
        return index >= 0 ? line.Substring(0, index) : line;
    }

    /// <summary>Splits a srcset value into candidates. A comma inside a data URL does not separate candidates.</summary>
    internal static IEnumerable<string> SplitSourceSet(string srcset) {
        int start = 0;
        for (int index = 0; index < srcset.Length; index++) {
            if (srcset[index] != ',') continue;
            string candidate = srcset.Substring(start, index - start).TrimStart();
            bool insideDataUrl = candidate.StartsWith("data:", System.StringComparison.OrdinalIgnoreCase)
                && !candidate.Any(char.IsWhiteSpace)
                && index + 1 < srcset.Length && !char.IsWhiteSpace(srcset[index + 1]);
            if (insideDataUrl) continue;
            yield return srcset.Substring(start, index - start);
            start = index + 1;
        }

        yield return srcset.Substring(start);
    }
}
