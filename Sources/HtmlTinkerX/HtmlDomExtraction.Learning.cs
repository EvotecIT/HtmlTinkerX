using AngleSharp.Dom;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HtmlTinkerX;

/// <summary>Learns record and field selectors from example values that are visible on the page.</summary>
public static partial class HtmlDomExtraction {
    // A price below one can start with the separator, as in $.75. After a letter it is punctuation, as in No.5 or Rs.500.
    private const string UnsignedNumberPattern = @"(?:(?<![\p{L}\d.,])[.,])?\d+(?:[ \u00A0\u202F'\u2019]\d{3}(?!\d)|[.,]\d+)*";
    // First number in a text, with grouped thousands and decimals in any common notation. A hyphen inside a code such as
    // SKU-15 is not a sign.
    private const string NumberPattern = @"(?:(?<![\p{L}\d])[-+\u2212])?" + UnsignedNumberPattern;
    private const int MaximumSkippedNumbers = 3;
    // Invariant 1,234.50; German 1.234,50; Polish 1 234,50; Swiss 1'234.50.
    private static readonly string[] NumberCultures = { string.Empty, "de-DE", "pl-PL", "de-CH" };
    // A complete date with a four-digit year: 2026-12-21, 21.12.2026, 21 December 2026 or Dec 21, 2026, with or without a time.
    private const string DatePattern =
        @"(?<![\p{L}\d./-])(?:\d{4}[-/.]\d{1,2}[-/.]\d{1,2}|\d{1,2}[-/.]\d{1,2}[-/.]\d{4}|\d{1,2}\.? \p{L}{3,12},? \d{4}|\p{L}{3,12} \d{1,2},? \d{4})(?!\d)(?:,?[T ]\d{1,2}:\d{2}(?::\d{2}(?:\.\d+)?)?(?: ?[AaPp][Mm])?(?: ?(?:Z|GMT|[+-]\d{2}:?\d{2})(?![\p{L}\d]))?)?";
    // Month first, day first, and month names in the languages whose numbers are recognised.
    private static readonly string[] DateCultures = { string.Empty, "en-GB", "de-DE", "pl-PL", "fr-FR" };
    private const int MaximumSkippedDates = 2;
    private static readonly char[] TextSeparators = { '|', '\u2022', '\u00B7', ';', '\u2013', '\u2014' };
    private static readonly HashSet<string> UnlearnableTags = new(StringComparer.Ordinal) {
        "html", "head", "body", "script", "style", "template", "noscript", "meta", "link", "title", "base"
    };
    // Class names produced by CSS tooling change with every site build.
    private static readonly Regex GeneratedClass = new(
        @"\d{4,}|^(?:css|sc|jsx|emotion)-|(?:^|[-_])(?=[A-Za-z]*\d)(?=\d*[A-Za-z])[A-Za-z0-9]{5,}$", RegexOptions.Compiled);
    private static readonly char[] SelectorQualifiers = { '.', '#', '[', ':' };
    private const int MaximumContainers = 5;
    private const int MaximumContainerClimb = 3;
    // A record can continue in this many siblings after the element that starts it.
    private const int MaximumSiblingSteps = 3;
    private const string PeriodicSelector = ":nth-child(";
    private const int MaximumExampleItems = 10;
    private const int CoverageSampleSize = 60;
    private const int FinalSampleSize = 2000;
    private const int MaximumContextLength = 80;
    private const int MaximumLabelledLineLength = 240;
    private const int MaximumNumberTextLength = 120;

    /// <summary>
    /// Works out how to extract every record on a page from one record you can see.
    /// </summary>
    /// <param name="html">HTML markup containing the example record.</param>
    /// <param name="example">Field names and the values one record shows, for example Title = "Blue lamp", Price = 12.5m.
    /// Text, numbers, dates and URLs are supported. A number or date example also makes the field return that type.
    /// A collection of values makes the field return every value, for example tags.</param>
    /// <param name="baseUri">Optional page URL used to resolve and compare relative links.</param>
    /// <returns>Learned selectors and field rules with their coverage. Check Confidence and Warnings before reuse.</returns>
    /// <exception cref="InvalidOperationException">An example value is not on the page, or no element contains the whole record.</exception>
    public static HtmlLearnedExtraction LearnFromExample(
        string html, IReadOnlyDictionary<string, object?> example, Uri? baseUri = null) =>
        LearnFromExample(html, new[] { example ?? throw new ArgumentNullException(nameof(example)) }, baseUri);

    /// <summary>
    /// Works out how to extract every record on a page from several records you can see. More examples help when one
    /// value appears in several places or when records differ in shape.
    /// </summary>
    /// <param name="html">HTML markup containing the example records.</param>
    /// <param name="examples">Example records. Every record must use field names from the first one.</param>
    /// <param name="baseUri">Optional page URL used to resolve and compare relative links.</param>
    /// <param name="commandSource">Optional source context used to build the suggested command. Its BaseUri is written to the command; baseUri is not added to it.</param>
    /// <returns>Learned selectors and field rules with their coverage.</returns>
    public static HtmlLearnedExtraction LearnFromExample(
        string html, IReadOnlyList<IReadOnlyDictionary<string, object?>> examples, Uri? baseUri = null,
        HtmlDomCommandSource? commandSource = null) {
        if (html == null) throw new ArgumentNullException(nameof(html));
        ValidateExamples(examples);

        using IDocument document = HtmlParser.ParseWithAngleSharp(html);
        HtmlDomIndex index = new(document);
        Uri? effectiveBaseUri = HtmlUriUtility.GetBaseUri(document, baseUri);
        Dictionary<string, List<ExampleMatch>>[] matches = examples
            .Select(example => example.ToDictionary(
                static field => field.Key,
                field => FindExampleMatches(index, field.Key, field.Value!, effectiveBaseUri),
                StringComparer.OrdinalIgnoreCase))
            .ToArray();

        IElement[] containers = FindContainers(index, matches[0]);
        SiblingRecord[] siblingRecords = FindSiblingRecords(index, matches[0]);
        if (containers.Length == 0 && siblingRecords.Length == 0) {
            throw new InvalidOperationException(
                "The example values were found, but not together in one part of the page. Check that they belong to the same record.");
        }

        LearnedCandidate? best = null;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (IElement container in containers) {
            IElement? item = container;
            for (int climb = 0; item != null && climb <= MaximumContainerClimb && !UnlearnableTags.Contains(item.LocalName); climb++) {
                foreach (string selector in BuildItemSelectors(item)) {
                    if (!seen.Add(selector)) continue;
                    LearnedCandidate? candidate = EvaluateItemSelector(index, selector, item, climb, examples, matches, effectiveBaseUri, best?.Score ?? 0);
                    if (candidate != null && (best == null || candidate.Score > best.Score)) best = candidate;
                }

                item = item.ParentElement;
            }
        }

        // One element per record is the simpler rule. Siblings win only when that element clearly holds several records.
        LearnedCandidate? enclosing = best;
        foreach (SiblingRecord record in siblingRecords) {
            foreach (string selector in BuildItemSelectors(record.Start)) {
                LearnedCandidate? candidate = EvaluateItemSelector(index, selector, record.Start, 0, examples, matches, effectiveBaseUri, best?.Score ?? 0, siblingSteps: record.Steps);
                if (candidate != null && candidate.Count > 1 && (enclosing == null || candidate.Count >= 2 * enclosing.Count)
                    && (best == null || candidate.Score > best.Score)) best = candidate;
            }
        }

        if (best == null || (ReferenceEquals(best, enclosing) && best.Count == 1)) {
            // Nothing marks where a record starts, as in plain rows that alternate, so only the position is left.
            foreach (SiblingRecord record in siblingRecords) {
                foreach (string selector in BuildPeriodicSelectors(index, record)) {
                    LearnedCandidate? candidate = EvaluateItemSelector(index, selector, record.Start, 0, examples, matches, effectiveBaseUri, best?.Score ?? 0, siblingSteps: record.Steps);
                    if (candidate != null && candidate.Count > 1 && candidate.Coverage >= 0.9
                        && (best == null || candidate.Score > best.Score)) best = candidate;
                }
            }
        }

        if (best == null) {
            throw new InvalidOperationException(
                "The example record was found, but no selector reads every example value from it. Try values copied exactly from the page, or fewer fields.");
        }

        if (best.Count > CoverageSampleSize) {
            // One record outside the sample can need another type, such as 12.50 among whole numbers.
            best = EvaluateItemSelector(index, best.Selector, best.ExampleItem, 0, examples, matches, effectiveBaseUri, sampleSize: FinalSampleSize, siblingSteps: best.SiblingSteps) ?? best;
        }

        best = ExcludeEmptyItems(index, best, examples, matches, effectiveBaseUri);
        return DescribeLearned(best, baseUri, commandSource);
    }

    private static void ValidateExamples(IReadOnlyList<IReadOnlyDictionary<string, object?>> examples) {
        if (examples == null) throw new ArgumentNullException(nameof(examples));
        if (examples.Count == 0 || examples[0] == null || examples[0].Count == 0) {
            throw new ArgumentException("At least one example field is required.", nameof(examples));
        }

        foreach (IReadOnlyDictionary<string, object?> example in examples) {
            foreach (KeyValuePair<string, object?> field in example) {
                if (string.IsNullOrWhiteSpace(field.Key)) throw new ArgumentException("Example field names cannot be empty.", nameof(examples));
                if (!examples[0].Keys.Contains(field.Key, StringComparer.OrdinalIgnoreCase)) {
                    throw new ArgumentException($"Example field '{field.Key}' is missing from the first example.", nameof(examples));
                }

                object?[] values = GetExampleValues(field.Value);
                if (values.Length == 0 || values.Any(static value => value == null || (value is string text && string.IsNullOrWhiteSpace(text)))) {
                    throw new ArgumentException($"Example field '{field.Key}' needs a value that is visible on the page.", nameof(examples));
                }

                object? unsupported = values.FirstOrDefault(static value =>
                    !IsNumber(value) && value is not (string or Uri or DateTime or DateTimeOffset));
                if (unsupported != null) {
                    throw new ArgumentException(
                        $"Example field '{field.Key}' has unsupported type '{unsupported.GetType().FullName}'. Use text, a number, a date or a URL.",
                        nameof(examples));
                }
            }
        }
    }

    private static bool IsList(object? value) => value is IEnumerable and not string;

    private static object?[] GetExampleValues(object? value) =>
        IsList(value) ? ((IEnumerable)value!).Cast<object?>().ToArray() : new[] { value };

    private static bool IsNumber(object? value) =>
        value is int or long or decimal or double or float or short or byte or uint or ushort or sbyte or ulong;

    private static bool IsWholeNumber(object value) => value is not (decimal or double or float);

    private static List<ExampleMatch> FindExampleMatches(HtmlDomIndex index, string name, object example, Uri? baseUri) {
        // A list is located by its first value; the remaining values are checked when the field rule is evaluated.
        object value = GetExampleValues(example)[0]!;
        List<ExampleMatch> matches = IsNumber(value) ? FindNumberMatches(index, value)
            : value is DateTime or DateTimeOffset ? FindDateMatches(index, value)
            : FindTextMatches(index, FormatExampleText(value), baseUri);
        if (matches.Count == 0) {
            throw new InvalidOperationException(
                $"The example value '{FormatExampleForMessage(value)}' for '{name}' is not on the page. "
                + "If a browser shows it, the page may add it with scripts; read the rendered page instead.");
        }

        return matches;
    }

    private static string FormatExampleForMessage(object? value) => value switch {
        DateTime { TimeOfDay.Ticks: 0 } or DateTimeOffset { TimeOfDay.Ticks: 0 } => ((IFormattable)value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime or DateTimeOffset => ((IFormattable)value).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    private static string FormatExampleText(object value) =>
        HtmlTextUtility.NormalizeWhitespace(value is Uri uri ? uri.OriginalString : (string)value);

    private static List<ExampleMatch> FindTextMatches(HtmlDomIndex index, string text, Uri? baseUri) {
        foreach (StringComparison comparison in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase }) {
            List<ExampleMatch> matches = new();
            foreach (IElement element in GetLearnableElements(index)) {
                if (index.GetText(element).Equals(text, comparison)) {
                    matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition()));
                } else if (element.Children.Length > 0 && HtmlTextUtility.NormalizeWhitespace(GetOwnText(element)).Equals(text, comparison)) {
                    matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition(), "::text"));
                }

                foreach (IAttr attribute in GetLearnableAttributes(element)) {
                    bool isUrl = IsUriAttribute(attribute.Name);
                    if (HtmlTextUtility.NormalizeWhitespace(attribute.Value).Equals(text, comparison)) {
                        matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition { Attribute = attribute.Name }));
                    } else if (isUrl && baseUri != null && ResolveUrl(attribute.Value, baseUri).Equals(text, comparison)) {
                        matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition { Attribute = attribute.Name, ResolveUrl = true }));
                    }
                }
            }

            if (matches.Count > 0) return matches;
        }

        return FindSurroundedTextMatches(index, text);
    }

    // "by Albert Einstein (about)" teaches the fixed words around the value.
    private static List<ExampleMatch> FindSurroundedTextMatches(HtmlDomIndex index, string text) {
        List<ExampleMatch> matches = new();
        foreach (IElement element in GetLearnableElements(index)) {
            string content = index.GetText(element);
            int start = content.IndexOf(text, StringComparison.Ordinal);
            if (start < 0
                || content.Length - text.Length > MaximumLabelledLineLength
                || element.Children.Any(child => index.GetText(child).IndexOf(text, StringComparison.Ordinal) >= 0)) {
                continue;
            }

            string before = content.Substring(0, start);
            string after = content.Substring(start + text.Length);
            if ((before.Length > 0 && char.IsLetterOrDigit(before[before.Length - 1]))
                || (after.Length > 0 && char.IsLetterOrDigit(after[0]))) {
                continue;
            }

            // Listed first, so it wins a tie: the whole-line rule would also read values added next to the wanted one.
            string? labelled = BuildLabelledPattern(before, after);
            if (labelled != null) matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition { Pattern = labelled }));

            if (before.Length + after.Length <= MaximumContextLength) {
                matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition {
                    Pattern = "^" + Regex.Escape(before) + "(.+?)" + Regex.Escape(after) + "$"
                }));
            }
        }

        return matches;
    }

    // "By: Ann | 1,200 downloads | Version: 1.4" has other values around the wanted one, so only its own part is fixed.
    private static string? BuildLabelledPattern(string before, string after) {
        int start = before.LastIndexOfAny(TextSeparators) + 1;
        int end = after.IndexOfAny(TextSeparators);
        if (start == 0 && end < 0) return null;
        string label = before.Substring(start).TrimStart();
        string rest = (end < 0 ? after : after.Substring(0, end)).TrimEnd();
        if (label.Length + rest.Length > MaximumContextLength || (!label.Any(char.IsLetter) && !rest.Any(char.IsLetter))) return null;
        // Only the separators around the example end the value, because others can be part of it, as in "North \u2013 South | Paperback".
        string separators = (start == 0 ? string.Empty : before[start - 1].ToString()) + (end < 0 ? string.Empty : after[end].ToString());
        return $@"(?:^|[{string.Concat(TextSeparators)}])\s*{Regex.Escape(label)}([^{separators}]+?){Regex.Escape(rest)}\s*(?:$|[{separators}])";
    }

    private static List<ExampleMatch> FindNumberMatches(HtmlDomIndex index, object value) {
        List<ExampleMatch> matches = new();
        decimal expected;
        try {
            expected = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        } catch (OverflowException) {
            return matches;
        }

        foreach (IElement element in GetLearnableElements(index)) {
            string text = index.GetText(element);
            // A parent repeats its child's text, so the innermost element is the one worth learning.
            if (text.Length <= MaximumNumberTextLength
                && !element.Children.Any(child => ContainsNumber(index.GetText(child), expected))) {
                AddNumberMatches(matches, element, null, text, expected, value);
            }

            foreach (IAttr attribute in GetLearnableAttributes(element)) {
                if (attribute.Value.Length <= 32) AddNumberMatches(matches, element, attribute.Name, attribute.Value, expected, value);
            }
        }

        return matches;
    }

    private static bool ContainsNumber(string text, decimal expected) =>
        text.Length <= MaximumNumberTextLength
        && NumberCultures.Any(culture => ReadNumbers(text, culture).Any(number => number == expected));

    private static IEnumerable<decimal?> ReadNumbers(string text, string culture) {
        CultureInfo format = CultureInfo.GetCultureInfo(culture);
        return Regex.Matches(text, NumberPattern, RegexOptions.CultureInvariant, TextPatternTimeout)
            .Cast<Match>()
            .Take(MaximumSkippedNumbers + 1)
            .Select(match => TryParseNumber(match.Value, format, out decimal number) ? number : (decimal?)null);
    }

    // "Pack of 3: $5.50" needs the second number. The skipped ones are atomic, so a text with fewer numbers gives none.
    private static string BuildNumberPattern(int skipped) =>
        skipped == 0 ? NumberPattern : $@"^(?:\D*(?>{UnsignedNumberPattern})){{{skipped}}}\D*?({NumberPattern})";

    private static void AddNumberMatches(
        List<ExampleMatch> matches, IElement element, string? attribute, string text, decimal expected, object value) {
        foreach (string culture in NumberCultures) {
            int skipped = 0;
            foreach (decimal? number in ReadNumbers(text, culture)) {
                if (number == expected) {
                    // Whole numbers stay whole when every record agrees; otherwise the decimal rule wins on coverage.
                    Type[] types = IsWholeNumber(value) ? new[] { typeof(int), typeof(long), typeof(decimal) } : new[] { typeof(decimal) };
                    string pattern = BuildNumberPattern(skipped);
                    matches.AddRange(types.Select(type => new ExampleMatch(element, new HtmlDomFieldDefinition {
                        Attribute = attribute,
                        DataType = type,
                        Pattern = pattern,
                        Culture = culture.Length == 0 ? null : culture
                    })));
                    break;
                }

                skipped++;
            }
        }
    }

    private static List<ExampleMatch> FindDateMatches(HtmlDomIndex index, object value) {
        List<ExampleMatch> matches = new();
        foreach (IElement element in GetLearnableElements(index)) {
            foreach (string? attribute in GetLearnableAttributes(element).Select(static item => (string?)item.Name).Concat(new string?[] { null })) {
                string text = attribute == null ? index.GetText(element) : element.GetAttribute(attribute)!;
                if (text.Length is < 6 or > 64 || !text.Any(char.IsDigit)) continue;
                if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                        DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
                    && IsSameDate(value, date)) {
                    matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition { Attribute = attribute, DataType = typeof(DateTimeOffset) }));
                }
            }

            string content = index.GetText(element);
            // A parent repeats its child's text, so the innermost element is the one worth learning, unless the date is also outside it.
            if (content.Length <= MaximumNumberTextLength
                && (element.Children.Length == 0 || DateCultures.Any(culture => FindDatePositions(content, culture, value).Count()
                    > element.Children.Sum(child => FindDatePositions(index.GetText(child), culture, value).Count())))) {
                AddDateMatches(matches, element, content, value);
            }
        }

        return matches;
    }

    // Finds "Last updated: 12/21/2026" and dates that are not written in the invariant order.
    private static void AddDateMatches(List<ExampleMatch> matches, IElement element, string text, object value) {
        DateTime date = value is DateTimeOffset offset ? offset.Date : (DateTime)value;
        HashSet<int> positions = new();
        foreach (string culture in DateCultures) {
            // Another culture is worth trying when it finds the date elsewhere in the text, or when the example leaves the
            // order or language open, as 04/04/2026 and 21 April 2026 do. The other examples and records then decide.
            foreach ((int skipped, bool hasMonthName) in FindDatePositions(text, culture, value)) {
                if (!positions.Add(skipped) && date.Day != date.Month && !hasMonthName) continue;
                matches.Add(new ExampleMatch(element, new HtmlDomFieldDefinition {
                    DataType = typeof(DateTimeOffset),
                    Pattern = skipped == 0 ? DatePattern : $"^(?:.*?(?>{DatePattern})){{{skipped}}}.*?({DatePattern})",
                    Culture = culture.Length == 0 ? null : culture
                }));
            }
        }
    }

    // The same date can appear twice, as "created" and "updated". Every position is returned, so other examples can decide.
    private static IEnumerable<(int Skipped, bool HasMonthName)> FindDatePositions(string text, string culture, object value) {
        if (text.Length > MaximumNumberTextLength || !text.Any(char.IsDigit)) yield break;
        CultureInfo format = CultureInfo.GetCultureInfo(culture);
        int skipped = 0;
        foreach (Match match in Regex.Matches(text, DatePattern, RegexOptions.CultureInvariant, TextPatternTimeout).Cast<Match>().Take(MaximumSkippedDates + 1)) {
            if (DateTimeOffset.TryParse(match.Value, format, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
                && IsSameDate(value, date)) {
                yield return (skipped, Regex.IsMatch(match.Value, @"\p{L}{3}", RegexOptions.CultureInvariant, TextPatternTimeout));
            }

            skipped++;
        }
    }

    // An example without a time matches any time on that day, because pages often show the day and store the time.
    private static bool IsSameDate(object example, DateTimeOffset actual) {
        if (example is DateTimeOffset offset) {
            return offset == actual || (offset.TimeOfDay == TimeSpan.Zero && offset.Date == actual.Date);
        }

        DateTime date = (DateTime)example;
        return date.TimeOfDay == TimeSpan.Zero
            ? date.Date == actual.Date
            : date.Kind == DateTimeKind.Local ? date.ToUniversalTime() == actual.UtcDateTime : date == actual.UtcDateTime || date == actual.DateTime;
    }

    private static IEnumerable<IElement> GetLearnableElements(HtmlDomIndex index) =>
        index.GetDescendants(index.Document.DocumentElement)
            .Where(static element => !UnlearnableTags.Contains(element.LocalName));

    private static IEnumerable<IAttr> GetLearnableAttributes(IElement element) =>
        element.Attributes.Where(static attribute =>
            !string.IsNullOrWhiteSpace(attribute.Value)
            && !attribute.Name.Equals("class", StringComparison.OrdinalIgnoreCase)
            && !attribute.Name.Equals("style", StringComparison.OrdinalIgnoreCase)
            && !attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase)
            && SafeCssIdentifier.IsMatch(attribute.Name));

    /// <summary>Smallest elements that contain at least one match for every example field.</summary>
    private static IElement[] FindContainers(HtmlDomIndex index, IReadOnlyDictionary<string, List<ExampleMatch>> matches) {
        List<ExampleMatch> rarest = matches.Values.OrderBy(static found => found.Count).First();
        int[][] positions = matches.Values.Select(found => GetSortedPositions(index, found)).ToArray();
        Dictionary<int, IElement> containers = new();
        foreach (ExampleMatch match in rarest) {
            for (IElement? element = match.Element; element != null; element = element.ParentElement) {
                if (!positions.All(found => index.ContainsAny(element, found))) continue;
                if (!UnlearnableTags.Contains(element.LocalName)) containers[index.GetPosition(element)] = element;
                break;
            }
        }

        return containers.Values
            .OrderBy(element => index.GetDescendants(element).Count)
            .ThenBy(index.GetPosition)
            .Take(MaximumContainers)
            .ToArray();
    }

    /// <summary>Shortest runs of neighbouring elements that together contain at least one match for every example field.</summary>
    private static SiblingRecord[] FindSiblingRecords(HtmlDomIndex index, IReadOnlyDictionary<string, List<ExampleMatch>> matches) {
        List<ExampleMatch> rarest = matches.Values.OrderBy(static found => found.Count).First();
        int[][] positions = matches.Values.Select(found => GetSortedPositions(index, found)).ToArray();
        Dictionary<int, SiblingRecord> records = new();
        foreach (ExampleMatch match in rarest) {
            for (IElement? element = match.Element; element != null && !UnlearnableTags.Contains(element.LocalName); element = element.ParentElement) {
                // The smallest element with every value is a record of its own, or holds this one.
                if (positions.All(found => index.ContainsAny(element, found))) break;
                SiblingRecord? record = FindSiblingRecord(index, element, positions);
                if (record == null) continue;
                records[index.GetPosition(record.Start)] = record;
                break;
            }
        }

        return records.Values
            .OrderBy(static record => record.Steps)
            .ThenBy(record => index.GetPosition(record.Start))
            .Take(MaximumContainers)
            .ToArray();
    }

    private static SiblingRecord? FindSiblingRecord(HtmlDomIndex index, IElement element, int[][] positions) {
        SiblingRecord? shortest = null;
        IElement? start = element;
        for (int before = 0; start != null && before <= MaximumSiblingSteps; before++, start = index.GetPreviousSibling(start)) {
            if (UnlearnableTags.Contains(start.LocalName) || !positions.Any(found => index.ContainsAny(start, found))) continue;
            for (int steps = Math.Max(before, 1); steps <= MaximumSiblingSteps && (shortest == null || steps < shortest.Steps); steps++) {
                IElement[] parts = GetRecordElements(index, start, steps).ToArray();
                if (parts.Length > steps && positions.All(found => parts.Any(part => index.ContainsAny(part, found)))) {
                    shortest = new SiblingRecord(start, steps);
                }
            }
        }

        return shortest;
    }

    /// <summary>The element that starts a record and the siblings it continues in.</summary>
    private static IEnumerable<IElement> GetRecordElements(HtmlDomIndex index, IElement start, int steps) {
        IElement? part = start;
        for (int step = 0; part != null && step <= steps; step++, part = index.GetNextSibling(part)) yield return part;
    }

    private static bool CrossesRecord(HtmlDomIndex index, IElement start, int steps, HashSet<int> starts) =>
        steps > 0 && GetRecordElements(index, start, steps).Skip(1).Any(part => starts.Contains(index.GetPosition(part)));

    // "+ tr:not(.story)" stops at the next record when a detail row is missing; "+ tr.detail" also tells optional rows apart.
    private static IEnumerable<string> BuildSiblingPrefixes(IElement[] parts, int step, string itemQualifier) {
        if (step == 0) return new[] { string.Empty };
        string Bounded(IElement part) => part.LocalName == parts[0].LocalName && itemQualifier.Length > 0
            ? $"{part.LocalName}:not({itemQualifier})" : part.LocalName;
        string Named(IElement part) {
            string selector = BuildLocalSelectors(part).First();
            return selector.IndexOf('.') > 0 && !part.Matches(parts[0].LocalName + itemQualifier) ? selector : Bounded(part);
        }

        IElement[] walked = parts.Skip(1).Take(step).ToArray();
        return new[] {
            string.Concat(walked.Select(part => $"+ {Bounded(part)} ")),
            string.Concat(walked.Select(part => $"+ {Named(part)} "))
        }.Distinct();
    }

    /// <summary>What tells an item apart from other elements with its tag: ".story" in "table > tr.story".</summary>
    private static string GetItemQualifier(string selector) {
        int refinement = selector.IndexOf(":has(", StringComparison.Ordinal);
        string compound = (refinement < 0 ? selector : selector.Substring(0, refinement));
        for (int end = FindTopLevel(compound, CompoundEnd, 0); end >= 0; end = FindTopLevel(compound, CompoundEnd, 0)) {
            compound = compound.Substring(end + 1);
        }

        int qualifier = compound.IndexOfAny(SelectorQualifiers);
        return qualifier < 0 || compound.IndexOf(PeriodicSelector, StringComparison.Ordinal) >= 0 ? string.Empty : compound.Substring(qualifier);
    }

    private static int[] GetSortedPositions(HtmlDomIndex index, IEnumerable<ExampleMatch> matches) =>
        matches.Select(match => index.GetPosition(match.Element)).Distinct().OrderBy(static position => position).ToArray();

    private static IEnumerable<string> BuildItemSelectors(IElement item) {
        string[] own = BuildLocalSelectors(item).ToArray();
        foreach (string selector in own) yield return selector;
        IElement? parent = item.ParentElement;
        if (parent == null || UnlearnableTags.Contains(parent.LocalName)) yield break;
        foreach (string parentSelector in BuildLocalSelectors(parent)) {
            foreach (string selector in own) yield return parentSelector + " > " + selector;
        }

        // Rows sit in an anonymous tbody, so the table is what identifies them.
        IElement? grandparent = parent.ParentElement;
        if (grandparent == null || parent.ClassList.Length > 0 || UnlearnableTags.Contains(grandparent.LocalName)) yield break;
        foreach (string grandparentSelector in BuildLocalSelectors(grandparent)) {
            foreach (string selector in own) yield return $"{grandparentSelector} > {parent.LocalName} > {selector}";
        }
    }

    // Every second row, or every third when a spacer separates the records.
    private static IEnumerable<string> BuildPeriodicSelectors(HtmlDomIndex index, SiblingRecord record) {
        IElement? parent = record.Start.ParentElement;
        if (parent == null) yield break;
        int position = 1;
        for (IElement? before = index.GetPreviousSibling(record.Start); before != null; before = index.GetPreviousSibling(before)) position++;
        for (int period = record.Steps + 1; period <= record.Steps + 2; period++) {
            string offset = position % period == 0 ? string.Empty : "+" + (position % period);
            foreach (string parentSelector in BuildLocalSelectors(parent)) {
                yield return $"{parentSelector} > {record.Start.LocalName}{PeriodicSelector}{period}n{offset})";
            }
        }
    }

    private static IEnumerable<string> BuildLocalSelectors(IElement element) {
        string[] classes = element.ClassList
            .Where(static name => SafeCssIdentifier.IsMatch(name) && !IsUnstableClass(name))
            .Distinct(StringComparer.Ordinal)
            .Take(6)
            .ToArray();
        foreach (string name in classes) yield return element.LocalName + "." + name;
        string complete = BuildLocalSelector(element, includeSemanticAttribute: true);
        if (complete != element.LocalName && !(classes.Length == 1 && complete == element.LocalName + "." + classes[0])) yield return complete;
        string? id = element.Id;
        if (!string.IsNullOrEmpty(id) && SafeCssIdentifier.IsMatch(id!) && !HtmlElementFingerprint.GeneratedValue.IsMatch(id!)) {
            yield return element.LocalName + "#" + id;
        }

        yield return element.LocalName;
    }

    private static LearnedCandidate? EvaluateItemSelector(
        HtmlDomIndex index, string selector, IElement item, int climb,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> examples,
        IReadOnlyList<Dictionary<string, List<ExampleMatch>>> matches, Uri? baseUri, double scoreToBeat = 0,
        int sampleSize = CoverageSampleSize, int siblingSteps = 0) {
        IReadOnlyList<IElement>? items = index.Select(index.Document.DocumentElement, selector);
        if (items == null || items.Count == 0) return null;
        // More records are better evidence, but only while they still have the example's fields.
        double evidence = items.Count == 1 ? 0.4 : 1 - (0.5 / (items.Count + 1));
        if (evidence <= scoreToBeat) return null;

        HashSet<int> starts = new(items.Select(index.GetPosition));
        IElement[] exampleItems = new IElement[examples.Count];
        exampleItems[0] = item;
        for (int example = 1; example < examples.Count; example++) {
            int[][] positions = matches[example].Values.Select(field => GetSortedPositions(index, field)).ToArray();
            IElement[] found = items.Where(candidate => candidate != item
                && positions.All(field => GetRecordElements(index, candidate, siblingSteps).Any(part => index.ContainsAny(part, field)))).Take(MaximumExampleItems).ToArray();
            if (found.Length == 0) return null;
            // A short example such as Stock = 3 can also match an unrelated value, so take the record the same rules can read.
            exampleItems[example] = found.Length == 1 ? found[0] : found.FirstOrDefault(candidate => {
                IElement[] known = exampleItems.Take(example).Concat(new[] { candidate }).ToArray();
                IReadOnlyDictionary<string, object?>[] shown = examples.Take(example + 1).ToArray();
                // Later examples can spell a field with different casing, so the names come from the first one.
                return examples[0].Keys.Where(name => examples[example].Keys.Contains(name, StringComparer.OrdinalIgnoreCase)).All(name =>
                    FindBestRule(index, name, known, known, shown, matches[0][name], baseUri, siblingSteps, starts, GetItemQualifier(selector)) != null);
            }) ?? found[0];
        }

        // An item that is also the next part of a record means the selector does not mark where records start.
        if (siblingSteps > 0 && (exampleItems.Any(start => CrossesRecord(index, start, siblingSteps, starts))
            || 2 * items.Count(start => CrossesRecord(index, start, siblingSteps, starts)) > items.Count)) return null;
        IElement[] sample = SampleItems(items, exampleItems, sampleSize);
        List<LearnedRule> rules = new();
        foreach (string name in examples[0].Keys) {
            LearnedRule? rule = FindBestRule(index, name, exampleItems, sample, examples, matches[0][name], baseUri, siblingSteps, starts, GetItemQualifier(selector));
            if (rule == null) return null;
            rules.Add(rule);
        }

        double coverage = rules.Average(static rule => rule.Coverage);
        double score = rules.Average(static rule => rule.Coverage * (0.7 + (0.3 * rule.Resemblance))) * evidence;
        if (HasNestedItems(index, items)) score *= 0.5;
        // Records of one list sit at the same depth under the same tags; unrelated elements with that selector rarely do.
        score *= 0.5 + (0.5 * sample.Count(candidate => index.HasSameTagPath(candidate, item)) / sample.Length);
        score *= 0.75 + (0.25 * sample.Count(candidate => SharesClass(candidate, item)) / sample.Length);
        score -= (0.001 * climb) + GetSelectorPenalty(selector);
        // An owner link can carry the package name in an attribute, while the name people see is outside of it.
        // Such an element is a part of the record.
        IElement[] parts = GetRecordElements(index, item, siblingSteps).ToArray();
        score -= 0.2 * rules.Count(rule => rule.Definition.Attribute != null
            && matches[0][rule.Name].Any(static match => match.Definition.Attribute == null)
            && !matches[0][rule.Name].Any(match => match.Definition.Attribute == null && parts.Any(part => index.Contains(part, match.Element)))) / rules.Count;
        return new LearnedCandidate(selector, items.Count, coverage, score, rules.OrderBy(static rule => rule.Position).ToArray(), item, siblingSteps);
    }

    private static IElement[] SampleItems(IReadOnlyList<IElement> items, IElement[] exampleItems, int size) {
        if (items.Count <= size) return items.ToArray();
        return Enumerable.Range(0, size)
            .Select(position => items[(int)((long)position * items.Count / size)])
            .Concat(exampleItems)
            .Distinct()
            .ToArray();
    }

    private static bool HasNestedItems(HtmlDomIndex index, IReadOnlyList<IElement> items) {
        for (int position = 1; position < items.Count; position++) {
            if (index.Contains(items[position - 1], items[position])) return true;
        }

        return false;
    }

    private static LearnedRule? FindBestRule(
        HtmlDomIndex index, string name, IElement[] exampleItems, IElement[] sample,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> examples, List<ExampleMatch> matches, Uri? baseUri, int siblingSteps,
        HashSet<int> starts, string itemQualifier) {
        object?[] shown = examples.SelectMany(example => example.Where(field => field.Key.Equals(name, StringComparison.OrdinalIgnoreCase)))
            .Select(static field => field.Value).ToArray();
        bool all = shown.Any(IsList);
        LearnedRule? best = null;
        HashSet<string> seen = new(StringComparer.Ordinal);
        IElement[] parts = GetRecordElements(index, exampleItems[0], siblingSteps).ToArray();
        foreach (ExampleMatch match in matches) {
            int step = Array.FindIndex(parts, part => index.Contains(part, match.Element));
            if (step < 0) continue;
            foreach (string prefix in BuildSiblingPrefixes(parts, step, itemQualifier))
            foreach (string selector in BuildFieldSelectors(index, parts[step], match.Element)) {
                // Otherwise the rule reads the example through a later match, and a missing value would return its neighbour.
                if (!all && selector.Length > 0 && !ReferenceEquals(index.First(parts[step], selector), match.Element)) continue;
                HtmlDomFieldDefinition definition = match.Definition.Clone();
                definition.Selector = (prefix + selector).TrimEnd() + match.Suffix;
                definition.All = all;
                if (!seen.Add(string.Join("\n", definition.Selector, definition.Attribute, definition.DataType?.Name, definition.Culture, definition.Pattern, definition.ResolveUrl))) {
                    continue;
                }

                if (!ReadsExamples(index, definition, name, exampleItems, examples, baseUri)) continue;
                int read = 0;
                int truncated = 0;
                int unlike = 0;
                int misplaced = 0;
                double resemblance = 0;
                object?[] exampleValues = definition.All ? (object?[])ReadLearnedValue(index, exampleItems[0], definition, name, baseUri)! : Array.Empty<object?>();
                int examplesRead = Math.Max(1, exampleValues.Length);
                // People copy a list from its start, so values before the first one are a label or belong to another list.
                bool startsEarly = definition.All && !ReadsExampleValue(definition, GetExampleValues(shown[0])[0]!, exampleValues[0], baseUri);
                foreach (IElement item in sample) {
                    object? value = ReadLearnedValue(index, item, definition, name, baseUri);
                    if (value == null || (value is string text && text.Length == 0) || (value is object?[] list && list.Length == 0)) continue;
                    read++;
                    IElement source = GetRecordElements(index, item, step).Last();
                    resemblance += GetResemblance(index, source, selector, match.Element);
                    IElement first = selector.Length == 0 ? source : index.First(source, selector)!;
                    if (!HasExampleClass(source, first, parts[step], match.Element) || (step > 0 && !SharesClass(source, parts[step]))) unlike++;
                    // The value belongs to the next record, or to a later element because the first one lacks the attribute.
                    if (CrossesRecord(index, item, step, starts)
                        || (definition.Attribute != null && !first.HasAttribute(definition.Attribute))) misplaced++;
                    if (value is string title && (title.EndsWith("...", StringComparison.Ordinal) || title.EndsWith("\u2026", StringComparison.Ordinal))) truncated++;
                }

                double coverage = (double)read / sample.Length;
                resemblance = read == 0 ? 0 : resemblance / read;
                // A list rule that also reads other values from the example record is the wrong rule, however often it matches.
                // Lists often shorten visible titles and keep the full text in an attribute.
                // When most records mark the value with the example's class, a value without it is something else. Missing beats wrong.
                double suspicious = 1.5 * (misplaced + (2 * unlike < read ? unlike : 0)) / sample.Length;
                double score = coverage - suspicious - (definition.All ? (double)(examplesRead - GetExampleValues(examples[0][name]).Length) / examplesRead : 0)
                    - (startsEarly ? 0.2 : 0)
                    - (0.1 * (1 - resemblance))
                    - (0.1 * truncated / sample.Length) - GetSelectorPenalty(definition.Selector)
                    - (definition.Attribute != null && !IsUriAttribute(definition.Attribute) ? 0.001 : 0)
                    - (definition.Pattern?[0] == '^' && definition.DataType != null ? 0.005 : 0)
                    // A complete datetime attribute can hold the time that the visible date leaves out.
                    - (definition.Pattern != null && definition.DataType == typeof(DateTimeOffset) ? 0.002 : 0)
                    - (definition.DataType == typeof(long) ? 0.0001 : definition.DataType == typeof(decimal) ? 0.0002 : 0);
                if (best == null || score > best.Score) {
                    best = new LearnedRule(name, definition, coverage, resemblance, score, match.Element, index.GetPosition(match.Element), step, selector);
                }
            }
        }

        return best;
    }

    // A selector such as "a" reads something from most records; the same place in the markup shows it is the same field.
    private static double GetResemblance(HtmlDomIndex index, IElement item, string selector, IElement example) {
        IElement? element = selector.Length == 0 ? item : index.First(item, selector);
        if (element == null) return 0;
        return (index.HasSameTagPath(element, example) ? 0.5 : 0) + (SharesClass(element, example) ? 0.5 : 0);
    }

    // Plain elements such as a link are told apart by the class around them, unless that is the record itself.
    private static bool HasExampleClass(IElement item, IElement element, IElement exampleItem, IElement example) {
        if (!SharesClass(element, example)) return false;
        if (example.ClassList.Length > 0 || element == item || example == exampleItem) return true;
        IElement parent = element.ParentElement!;
        IElement exampleParent = example.ParentElement!;
        return parent == item || exampleParent == exampleItem || SharesClass(parent, exampleParent);
    }

    private static bool SharesClass(IElement element, IElement example) =>
        example.ClassList.Length == 0 ? element.ClassList.Length == 0 : example.ClassList.Any(element.ClassList.Contains);

    private static IEnumerable<string> BuildFieldSelectors(HtmlDomIndex index, IElement item, IElement element) {
        if (ReferenceEquals(item, element)) {
            yield return string.Empty;
            yield break;
        }

        string[] own = BuildLocalSelectors(element).ToArray();
        foreach (string selector in own) yield return selector;
        IElement? parent = element.ParentElement;
        if (parent != null && !ReferenceEquals(parent, item)) {
            foreach (string parentSelector in BuildLocalSelectors(parent)) {
                foreach (string selector in own) yield return parentSelector + " > " + selector;
            }
        }

        int position = index.GetPositionOfType(element);
        if (position > 0) yield return $"{element.LocalName}:nth-of-type({position})";
        string? path = BuildPositionalSelector(item, element, index);
        if (path != null) yield return path;
    }

    // Small enough to only separate selectors that read the same records.
    private static double GetSelectorPenalty(string selector) {
        double penalty = selector.Length * 0.00002;
        string target = selector.Split(' ').Last();
        if (target.Length > 0 && target.IndexOfAny(SelectorQualifiers) < 0) penalty += 0.003;
        if (selector.IndexOf('#') >= 0) penalty += 0.002;
        if (selector.IndexOf(":nth-of-type", StringComparison.Ordinal) >= 0) penalty += 0.004;
        if (selector.Split('.').Skip(1).Any(static part => GeneratedClass.IsMatch(part.Split(' ', ':', '[', '#')[0]))) penalty += 0.006;
        return penalty;
    }

    private static bool ReadsExamples(
        HtmlDomIndex index, HtmlDomFieldDefinition definition, string name, IElement[] exampleItems,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> examples, Uri? baseUri) {
        for (int example = 0; example < examples.Count; example++) {
            object? expected = examples[example]
                .Where(field => field.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                .Select(static field => field.Value)
                .FirstOrDefault();
            if (expected == null) continue;
            object? actual = ReadLearnedValue(index, exampleItems[example], definition, name, baseUri);
            List<object?> actualValues = new(definition.All ? actual as object?[] ?? Array.Empty<object?>() : new[] { actual });
            foreach (object? value in GetExampleValues(expected)) {
                int found = actualValues.FindIndex(item => ReadsExampleValue(definition, value!, item, baseUri));
                if (found < 0) return false;
                // A value shown twice has to be there twice.
                actualValues.RemoveAt(found);
            }
        }

        return true;
    }

    // URL attributes are read as absolute URLs, and the example may show the link the way the page writes it.
    private static bool ReadsExampleValue(HtmlDomFieldDefinition definition, object expected, object? actual, Uri? baseUri) =>
        IsExampleValue(expected, actual)
        || ((definition.ResolveUrl || (definition.Attribute != null && IsUriAttribute(definition.Attribute)))
            && expected is (string or Uri) && IsExampleValue(ResolveUrl(FormatExampleText(expected), baseUri), actual));

    private static bool IsExampleValue(object expected, object? actual) {
        if (actual == null) return false;
        if (IsNumber(expected)) {
            return IsNumber(actual)
                && Convert.ToDecimal(expected, CultureInfo.InvariantCulture) == Convert.ToDecimal(actual, CultureInfo.InvariantCulture);
        }

        if (expected is DateTime or DateTimeOffset) return actual is DateTimeOffset date && IsSameDate(expected, date);
        return HtmlTextUtility.NormalizeWhitespace(actual.ToString()).Equals(FormatExampleText(expected), StringComparison.OrdinalIgnoreCase);
    }

    private static object? ReadLearnedValue(HtmlDomIndex index, IElement item, HtmlDomFieldDefinition definition, string name, Uri? baseUri) {
        try {
            return ConvertFieldValues(ReadFieldValues(item, definition, name, baseUri, out _, index), definition, name, 0);
        } catch (Exception exception) when (exception is FormatException or ArgumentException) {
            return null;
        }
    }

    // Header and separator rows share the record's tag but none of its fields.
    private static LearnedCandidate ExcludeEmptyItems(
        HtmlDomIndex index, LearnedCandidate best, IReadOnlyList<IReadOnlyDictionary<string, object?>> examples,
        IReadOnlyList<Dictionary<string, List<ExampleMatch>>> matches, Uri? baseUri) {
        if (best.Coverage >= 1) return best;
        LearnedCandidate result = best;
        foreach (LearnedRule rule in best.Rules.OrderByDescending(static rule => rule.Coverage)) {
            string fieldSelector = Regex.Replace(rule.Definition.Selector, "::text$", string.Empty);
            if (fieldSelector.Length == 0) continue;
            LearnedCandidate? refined = EvaluateItemSelector(
                index, $"{best.Selector}:has({fieldSelector})", best.ExampleItem, 0, examples, matches, baseUri, sampleSize: FinalSampleSize, siblingSteps: best.SiblingSteps);
            if (refined != null && refined.Count > 1 && refined.Coverage > result.Coverage + 0.0001
                && KeepsEveryRecord(index, best, refined.Selector, baseUri)) {
                result = refined;
            }
        }

        return result;
    }

    // A dropped element may have a stray value, such as a link in a header cell, but nothing where a record has its value.
    private static bool KeepsEveryRecord(HtmlDomIndex index, LearnedCandidate best, string refinedSelector, Uri? baseUri) {
        return index.Select(index.Document.DocumentElement, best.Selector)!
            .Where(item => !index.Matches(item, refinedSelector))
            .All(item => !best.Rules.Any(rule => ReadLearnedValue(index, item, rule.Definition, rule.Name, baseUri)
                    is not (null or "" or object?[] { Length: 0 })
                && GetResemblance(index, GetRecordElements(index, item, rule.Step).Last(), rule.PartSelector, rule.Example) >= 1));
    }

    private static HtmlLearnedExtraction DescribeLearned(LearnedCandidate best, Uri? baseUri, HtmlDomCommandSource? commandSource) {
        List<string> warnings = new();
        if (best.Count == 1) {
            warnings.Add("Only the example record was found. The other records may use different markup; add a second example to connect them.");
        }

        bool periodic = best.Selector.Contains(PeriodicSelector);
        if (periodic) {
            warnings.Add("Records are found by counting rows because nothing in the markup shows where one starts. An extra row, such as an advert, would shift the ones after it.");
        }

        HtmlLearnedField[] fields = best.Rules.Select(static rule => new HtmlLearnedField {
            Name = rule.Name,
            Definition = rule.Definition,
            CoveragePercent = (int)Math.Round(rule.Coverage * 100)
        }).ToArray();
        foreach (HtmlLearnedField field in fields.Where(static field => field.CoveragePercent < 50)) {
            warnings.Add($"Only {field.CoveragePercent}% of the records have '{field.Name}'.");
        }

        foreach (IGrouping<string, HtmlLearnedField> shared in fields
            .GroupBy(static field => string.Join("\n", field.Definition.Selector, field.Definition.Attribute, field.Definition.Pattern))
            .Where(static group => group.Count() > 1)) {
            warnings.Add($"{string.Join(" and ", shared.Select(static field => $"'{field.Name}'"))} read the same place because the example "
                + "shows the same value. Add a second example record where they differ.");
        }

        Dictionary<string, HtmlDomFieldDefinition> properties = new(StringComparer.OrdinalIgnoreCase);
        foreach (HtmlLearnedField field in fields) properties[field.Name] = field.Definition;
        return new HtmlLearnedExtraction {
            ItemSelector = best.Selector,
            ItemCount = best.Count,
            Confidence = !periodic && best.Count >= 3 && best.Coverage >= 0.9 && fields.Length > 1 ? "High" : best.Count >= 2 && best.Coverage >= 0.6 ? "Medium" : "Low",
            Fields = fields,
            Properties = properties,
            BaseUri = baseUri,
            Warnings = warnings,
            SuggestedCommand = BuildLearnedCommand(best.Selector, fields, commandSource ?? new HtmlDomCommandSource { BaseUri = baseUri })
        };
    }

    private static string BuildLearnedCommand(string itemSelector, IEnumerable<HtmlLearnedField> fields, HtmlDomCommandSource source) {
        StringBuilder builder = new();
        builder.Append("Select-HtmlData ").Append(BuildCommandSource(source).Command)
            .Append(" -ItemSelector '").Append(EscapePowerShellSingleQuotedString(itemSelector)).AppendLine("' -Property ([ordered]@{");
        foreach (HtmlLearnedField field in fields) {
            HtmlDomFieldDefinition definition = field.Definition;
            List<string> parts = new() { $"Selector = '{EscapePowerShellSingleQuotedString(definition.Selector)}'" };
            if (definition.Selector.Length == 0) parts.Add("Self = $true");
            if (definition.Attribute != null) parts.Add($"Attribute = '{EscapePowerShellSingleQuotedString(definition.Attribute)}'");
            if (definition.ResolveUrl) parts.Add("ResolveUrl = $true");
            if (definition.All) parts.Add("All = $true");
            if (definition.Pattern != null) parts.Add($"Pattern = '{EscapePowerShellSingleQuotedString(definition.Pattern)}'");
            if (definition.DataType != null) parts.Add($"DataType = [{GetPowerShellTypeName(definition.DataType)}]");
            if (definition.Culture != null) parts.Add($"Culture = '{definition.Culture}'");
            builder.Append("    '").Append(EscapePowerShellSingleQuotedString(field.Name)).Append("' = ")
                .AppendLine(parts.Count == 1 ? parts[0].Substring("Selector = ".Length) : "@{ " + string.Join("; ", parts) + " }");
        }

        return builder.Append("})").ToString();
    }

    private static string GetPowerShellTypeName(Type type) =>
        type == typeof(int) ? "int" : type == typeof(long) ? "long" : type == typeof(decimal) ? "decimal" : type.Name;

    private sealed class ExampleMatch {
        internal ExampleMatch(IElement element, HtmlDomFieldDefinition definition, string suffix = "") {
            Element = element;
            Definition = definition;
            Suffix = suffix;
        }

        internal IElement Element { get; }
        internal HtmlDomFieldDefinition Definition { get; }
        internal string Suffix { get; }
    }

    private sealed class SiblingRecord {
        internal SiblingRecord(IElement start, int steps) {
            Start = start;
            Steps = steps;
        }

        internal IElement Start { get; }
        internal int Steps { get; }
    }

    private sealed class LearnedRule {
        internal LearnedRule(string name, HtmlDomFieldDefinition definition, double coverage, double resemblance, double score,
            IElement example, int position, int step, string partSelector) {
            Name = name;
            Definition = definition;
            Coverage = coverage;
            Resemblance = resemblance;
            Score = score;
            Example = example;
            Position = position;
            Step = step;
            PartSelector = partSelector;
        }

        internal string Name { get; }
        internal HtmlDomFieldDefinition Definition { get; }
        internal double Coverage { get; }
        internal double Resemblance { get; }
        internal double Score { get; }
        internal IElement Example { get; }
        internal int Position { get; }
        /// <summary>Siblings between the item and the part that holds the value.</summary>
        internal int Step { get; }
        internal string PartSelector { get; }
    }

    private sealed class LearnedCandidate {
        internal LearnedCandidate(string selector, int count, double coverage, double score, LearnedRule[] rules, IElement exampleItem, int siblingSteps) {
            Selector = selector;
            Count = count;
            Coverage = coverage;
            Score = score;
            Rules = rules;
            ExampleItem = exampleItem;
            SiblingSteps = siblingSteps;
        }

        internal string Selector { get; }
        internal int Count { get; }
        internal double Coverage { get; }
        internal double Score { get; }
        internal LearnedRule[] Rules { get; }
        internal IElement ExampleItem { get; }
        internal int SiblingSteps { get; }
    }
}
