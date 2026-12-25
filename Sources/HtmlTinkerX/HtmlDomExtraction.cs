using AngleSharp.Dom;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HtmlTinkerX;

/// <summary>
/// CSS-first static DOM selection, repeated-record extraction, and selector discovery.
/// </summary>
public static partial class HtmlDomExtraction {
    private const int FieldSampleItemCount = 20;
    private static readonly string[] CandidateTags = { "article", "div", "li", "section", "tr" };
    private static readonly string[] UriAttributes = {
        "href", "src", "action", "poster", "data-src", "data-lazy-src", "data-original",
        "srcset", "data-srcset", "data-lazy-srcset", "data-original-srcset"
    };
    private static readonly string[] MediaSourceAttributes = {
        "data-src", "data-lazy-src", "data-original",
        "data-srcset", "data-lazy-srcset", "data-original-srcset", "srcset", "src"
    };
    private static readonly string[] SourceSetAttributes = {
        "srcset", "data-srcset", "data-lazy-srcset", "data-original-srcset"
    };
    private static readonly string[] SemanticAttributes = { "data-type", "itemprop", "name", "role" };
    internal static readonly Regex SafeCssIdentifier = new(@"^-?[_a-zA-Z]+[_a-zA-Z0-9-]*$", RegexOptions.Compiled);
    private static readonly char[] UnquotableValueCharacters = { '\'', '\\', '\n', '\r', '\f' };
    private static readonly Regex TrailingPosition = new(@":nth-of-type\(\d+\)$", RegexOptions.Compiled);
    private static readonly Regex PropertyTokenSplit = new(@"[^a-zA-Z0-9]+", RegexOptions.Compiled);

    /// <summary>
    /// Selects elements with a CSS selector from static HTML.
    /// </summary>
    /// <param name="html">HTML markup to parse.</param>
    /// <param name="selector">CSS selector to evaluate.</param>
    /// <param name="first">Return only the first matching element.</param>
    /// <returns>Matching AngleSharp elements in document order.</returns>
    public static IReadOnlyList<IElement> SelectElements(string html, string selector, bool first = false) {
        if (html == null) {
            throw new ArgumentNullException(nameof(html));
        }

        if (string.IsNullOrWhiteSpace(selector)) {
            throw new ArgumentException("CSS selector cannot be empty.", nameof(selector));
        }

        if (ParseValueSelector(selector) is HtmlValueSelector valueSelector) {
            throw new ArgumentException(
                $"CSS selector '{selector}' ends with {valueSelector.PseudoElement} and selects strings, not elements. Use SelectValues instead.",
                nameof(selector));
        }

        IDocument document = HtmlParser.ParseWithAngleSharp(html);
        try {
            if (first) {
                IElement? match = document.QuerySelector(selector);
                return match == null ? Array.Empty<IElement>() : new[] { match };
            }

            return document.QuerySelectorAll(selector).ToArray();
        } catch (Exception exception) {
            throw new ArgumentException($"CSS selector '{selector}' is invalid: {exception.Message}", nameof(selector), exception);
        }
    }

    /// <summary>
    /// Extracts property dictionaries from repeated elements selected with CSS.
    /// </summary>
    /// <param name="html">HTML markup to parse.</param>
    /// <param name="itemSelector">CSS selector matching each repeated item.</param>
    /// <param name="properties">Property definitions evaluated relative to each item.</param>
    /// <param name="baseUri">Optional page URL used to resolve relative URL attributes.</param>
    /// <returns>One extraction record per selected item.</returns>
    public static IReadOnlyList<HtmlDomExtractionRecord> Extract(
        string html,
        string itemSelector,
        IReadOnlyDictionary<string, HtmlDomFieldDefinition> properties,
        Uri? baseUri = null) {
        if (html == null) {
            throw new ArgumentNullException(nameof(html));
        }

        if (string.IsNullOrWhiteSpace(itemSelector)) {
            throw new ArgumentException("Item selector cannot be empty.", nameof(itemSelector));
        }

        if (properties == null || properties.Count == 0) {
            throw new ArgumentException("At least one property definition is required.", nameof(properties));
        }

        IDocument document = HtmlParser.ParseWithAngleSharp(html);
        return Extract(
            document,
            itemSelector,
            properties,
            GetEffectiveBaseUri(document, baseUri));
    }

    private static IReadOnlyList<HtmlDomExtractionRecord> Extract(
        IDocument document,
        string itemSelector,
        IReadOnlyDictionary<string, HtmlDomFieldDefinition> properties,
        Uri? effectiveBaseUri,
        HtmlDomIndex? index = null) {
        foreach (KeyValuePair<string, HtmlDomFieldDefinition> property in properties) {
            if (string.IsNullOrWhiteSpace(property.Key)) {
                throw new ArgumentException("Property names cannot be empty.", nameof(properties));
            }

            HtmlDomFieldDefinition definition = property.Value
                ?? throw new ArgumentException($"Property '{property.Key}' has no field definition.", nameof(properties));
            ValidateFieldConversion(definition, property.Key);
            ValidateCountBounds(definition.MinimumValueCount, definition.MaximumValueCount, property.Key);
        }

        IHtmlCollection<IElement> items;
        try {
            items = document.QuerySelectorAll(itemSelector);
        } catch (Exception exception) {
            throw new ArgumentException($"Item selector '{itemSelector}' is invalid: {exception.Message}", nameof(itemSelector), exception);
        }

        List<HtmlDomExtractionRecord> records = new(items.Length);
        for (int itemIndex = 0; itemIndex < items.Length; itemIndex++) {
            IElement item = items[itemIndex];
            Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, HtmlDomFieldDefinition> property in properties) {
                values[property.Key] = ExtractFieldValue(item, property.Value, property.Key, itemIndex, effectiveBaseUri, index);
            }

            records.Add(new HtmlDomExtractionRecord {
                Index = itemIndex,
                ItemSelector = itemSelector,
                Values = values
            });
        }

        return records;
    }

    /// <summary>
    /// Finds and ranks repeated static DOM structures, their likely fields, and link attributes.
    /// </summary>
    /// <param name="html">HTML markup to inspect.</param>
    /// <param name="query">Optional visible text, URL, id, class, or attribute fragment used to focus discovery.</param>
    /// <param name="baseUri">Optional page URL used for samples and the suggested command.</param>
    /// <param name="minimumRepeatCount">Minimum number of elements a candidate selector must match.</param>
    /// <param name="limit">Maximum number of ranked candidates to return.</param>
    /// <param name="commandSource">Optional source context used to build a replayable extraction command.</param>
    /// <returns>Ranked repeated-structure candidates.</returns>
    public static IReadOnlyList<HtmlDomSelectorCandidate> DiscoverSelectors(
        string html,
        string? query = null,
        Uri? baseUri = null,
        int minimumRepeatCount = 2,
        int limit = 10,
        HtmlDomCommandSource? commandSource = null) {
        if (html == null) {
            throw new ArgumentNullException(nameof(html));
        }

        if (minimumRepeatCount < 2) {
            throw new ArgumentOutOfRangeException(nameof(minimumRepeatCount), "Minimum repeat count must be at least two.");
        }

        if (limit <= 0) {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be greater than zero.");
        }

        return DiscoverSelectorsDocument(HtmlParser.ParseWithAngleSharp(html), query, baseUri, minimumRepeatCount, limit, commandSource);
    }

    internal static IReadOnlyList<HtmlDomSelectorCandidate> DiscoverSelectorsDocument(
        IDocument document, string? query = null, Uri? baseUri = null,
        int minimumRepeatCount = 2, int limit = 10, HtmlDomCommandSource? commandSource = null, HtmlDomIndex? index = null) {
        index ??= new HtmlDomIndex(document);
        Uri? effectiveBaseUri = GetEffectiveBaseUri(document, baseUri);
        string normalizedQuery = NormalizeWhitespace(query);
        HashSet<string> selectors = new(StringComparer.Ordinal);
        Dictionary<IElement, bool> queryMatches = new();
        Dictionary<string, HtmlDomSelectorFieldCandidate[]> fieldsByItems = new(StringComparer.Ordinal);
        bool MatchesQuery(IElement element) {
            if (!queryMatches.TryGetValue(element, out bool matches)) {
                matches = ElementOrDescendantMatchesQuery(element, normalizedQuery);
                queryMatches.Add(element, matches);
            }

            return matches;
        }

        foreach (IElement element in document.QuerySelectorAll(string.Join(",", CandidateTags))) {
            if (normalizedQuery.Length > 0 && !MatchesQuery(element)) {
                continue;
            }

            foreach (string selector in BuildCandidateSelectors(element)) {
                selectors.Add(selector);
            }
        }

        List<HtmlDomSelectorCandidate> candidates = new();
        foreach (string selector in selectors) {
            IReadOnlyList<IElement>? items = index.Select(document.DocumentElement, selector);
            if (items == null || items.Count < minimumRepeatCount) {
                continue;
            }

            if (normalizedQuery.Length > 0 && !items.Any(MatchesQuery)) {
                continue;
            }

            HtmlDomSelectorFieldCandidate[] fields = GetFields(items);
            if (fields.Length < 2 && !fields.Any(static field => field.IsSiblingList)) {
                continue;
            }

            string sampleText = index.GetText(items[0]);
            if (sampleText.Length > 240) {
                sampleText = sampleText.Substring(0, 237) + "...";
            }

            int score = ScoreCollection(items, fields, normalizedQuery, selector, index);
            candidates.Add(new HtmlDomSelectorCandidate {
                Selector = selector,
                Tag = items[0].LocalName,
                MatchCount = items.Count,
                Score = score,
                Reason = BuildCollectionReason(items, fields, normalizedQuery, index),
                SampleText = sampleText,
                Fields = fields
            });
        }

        return candidates
            .OrderByDescending(static candidate => candidate.Score)
            .ThenByDescending(static candidate => candidate.Fields.Length)
            .ThenBy(static candidate => candidate.MatchCount)
            .ThenBy(static candidate => candidate.Selector, StringComparer.Ordinal)
            .Take(limit)
            .Select((candidate, position) => {
                SuggestedCommandBuildResult suggested = BuildSuggestedCommand(
                    candidate.Selector,
                    candidate.Fields,
                    commandSource ?? new HtmlDomCommandSource { BaseUri = baseUri });
                candidate.Index = position;
                candidate.SuggestedCommand = suggested.Command;
                candidate.SuggestedCommandIsReplayable = suggested.IsReplayable;
                candidate.SuggestedCommandNote = suggested.Note;
                return candidate;
            })
            .ToArray();

        // Selectors such as div.card and div.card.wide often match the same items.
        HtmlDomSelectorFieldCandidate[] GetFields(IReadOnlyList<IElement> items) {
            string key = string.Join(",", items.Take(FieldSampleItemCount).Select(index.GetPosition));
            if (!fieldsByItems.TryGetValue(key, out HtmlDomSelectorFieldCandidate[]? fields)) {
                fields = DiscoverFields(items, effectiveBaseUri, index);
                fieldsByItems.Add(key, fields);
                return fields;
            }

            return fields.Select(static field => field.Clone()).ToArray();
        }
    }

    private static object? ExtractFieldValue(
        IElement item,
        HtmlDomFieldDefinition definition,
        string propertyName,
        int itemIndex,
        Uri? baseUri,
        HtmlDomIndex? index = null) {
        object?[] values = ReadFieldValues(item, definition, propertyName, baseUri, out _, index);
        return ConvertFieldValues(values, definition, propertyName, itemIndex);
    }

    private static object?[] ReadFieldValues(
        IElement item, HtmlDomFieldDefinition definition, string propertyName, Uri? baseUri, out int matchCount,
        HtmlDomIndex? index = null) {
        HtmlValueSelector? valueSelector = ParseFieldValueSelector(definition, propertyName);
        string elementSelector = valueSelector?.ElementSelector ?? definition.Selector;
        IReadOnlyList<IElement> matches;
        try {
            matches = string.IsNullOrWhiteSpace(elementSelector)
                ? new[] { item }
                : SelectFieldElements(item, elementSelector!, index);
        } catch (Exception exception) {
            throw new ArgumentException(
                $"Selector '{definition.Selector}' for property '{propertyName}' is invalid: {exception.Message}",
                nameof(definition.Selector),
                exception);
        }

        matchCount = matches.Count;
        // A pattern says what the value must look like. When the first match differs the value is missing, not somewhere else.
        IEnumerable<object?> values = matches
            .Select(match => valueSelector == null
                ? ReadElementValue(match, definition, baseUri, index)
                : valueSelector.Read(match, definition.ResolveUrl, baseUri))
            .Select(value => ApplyFieldPattern(value, definition, propertyName))
            .Where(value => value != null
                && (!definition.TreatEmptyAsMissing || !string.IsNullOrWhiteSpace(value as string)));
        if (!definition.All && definition.Pattern != null && matches.Count > 1) {
            object? first = valueSelector == null
                ? ReadElementValue(matches[0], definition, baseUri, index)
                : valueSelector.Read(matches[0], definition.ResolveUrl, baseUri);
            if (ApplyFieldPattern(first, definition, propertyName) == null) return Array.Empty<object?>();
        }

        // An indexed read only needs the value it returns, unless the rule also counts values.
        bool firstOnly = index != null && !definition.All && definition.MinimumValueCount == null && definition.MaximumValueCount == null;
        return (firstOnly ? values.Take(1) : values).ToArray();
    }

    private static object? ReadElementValue(
        IElement element, HtmlDomFieldDefinition definition, Uri? baseUri, HtmlDomIndex? index) {
        if (!string.IsNullOrWhiteSpace(definition.Attribute)) {
            return ReadAttributeValue(element, definition.Attribute!, definition.ResolveUrl, baseUri);
        }

        if (definition.ValueKind.Equals("Html", StringComparison.OrdinalIgnoreCase)) {
            return element.InnerHtml;
        }

        if (!definition.ValueKind.Equals("Text", StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException(
                $"Unsupported DOM field value kind '{definition.ValueKind}'. Use Text or Html.",
                nameof(definition.ValueKind));
        }

        return index?.GetText(element) ?? NormalizeWhitespace(element.TextContent);
    }

    private static HtmlDomSelectorFieldCandidate[] DiscoverFields(
        IReadOnlyList<IElement> items, Uri? baseUri, HtmlDomIndex index, bool completeStructuralEvidence = false) {
        int sampleItemCount = completeStructuralEvidence ? items.Count : Math.Min(items.Count, FieldSampleItemCount);
        Dictionary<string, FieldAccumulator> fields = new(StringComparer.Ordinal);
        for (int itemIndex = 0; itemIndex < sampleItemCount; itemIndex++) {
            IElement item = items[itemIndex];
            HashSet<string> seenInItem = new(StringComparer.Ordinal);
            foreach (IElement element in index.GetDescendants(item)) {
                foreach (FieldObservation observation in CreateFieldObservations(item, element, baseUri, index, completeStructuralEvidence)) {
                    string key = observation.Selector + "\n" + observation.Attribute;
                    if (!fields.TryGetValue(key, out FieldAccumulator? accumulator)) {
                        accumulator = new FieldAccumulator(observation.Selector, observation.Attribute, element);
                        fields.Add(key, accumulator);
                    }

                    accumulator.TotalMatchCount++;
                    accumulator.AnyElementHasChildren |= element.Children.Length > 0;
                    if (seenInItem.Add(key)) {
                        accumulator.ItemMatchCount++;
                    } else {
                        accumulator.MultiplePerItem = true;
                    }

                    if (observation.Value.Length > 0 && accumulator.SampleValues.Count < 5
                        && !accumulator.SampleValues.Contains(observation.Value, StringComparer.Ordinal)) {
                        accumulator.SampleValues.Add(observation.Value);
                    }
                }
            }
        }

        if (!completeStructuralEvidence) {
            MergeRepeatedSiblingFields(fields, items, sampleItemCount, baseUri, index);
        }

        List<HtmlDomSelectorFieldCandidate> candidates = new();
        foreach (FieldAccumulator field in fields.Values) {
            int coverage = (int)Math.Round(field.ItemMatchCount * 100d / sampleItemCount);
            if (coverage < 40 || field.SampleValues.Count == 0) {
                continue;
            }

            int score = coverage;
            if (field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase)) score += 30;
            if (field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase)
                && ContainsSemanticToken(field.Selector, "product", "detail", "overlay", "canonical")) score += 25;
            if (field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase)
                && ContainsSemanticToken(field.Selector, "brand", "manufacturer", "category")) score -= 10;
            if (field.Attribute.Equals("src", StringComparison.OrdinalIgnoreCase)
                || field.Attribute.Equals("data-src", StringComparison.OrdinalIgnoreCase)) score += 15;
            if (ContainsSemanticToken(field.Selector, "title", "name", "heading")) score += 25;
            if (ContainsSemanticToken(field.Selector, "price", "amount", "cost", "value")) score += 25;
            if (ContainsSemanticToken(field.Selector, "data-type='sell'", "data-type='buy'")) score += 25;
            if (ContainsSemanticToken(field.Selector, "fraction", "separator", "currency", "whole")) score -= 40;
            if (completeStructuralEvidence ? field.AnyElementHasChildren : field.Element.Children.Length > 0) score -= 25;
            if (field.MultiplePerItem) score -= 20;
            if (!completeStructuralEvidence && field.SampleValues.All(static value => value.Length <= 1)) score -= 20;

            candidates.Add(new HtmlDomSelectorFieldCandidate {
                Name = BuildPropertyName(field),
                Selector = field.Selector,
                Attribute = field.Attribute,
                ItemMatchCount = field.ItemMatchCount,
                CoveragePercent = coverage,
                MultiplePerItem = field.MultiplePerItem,
                IsSiblingList = field.IsSiblingList,
                SampleValues = field.SampleValues.ToArray(),
                Score = score
            });
        }

        HtmlDomSelectorFieldCandidate[] ranked = candidates
            .OrderByDescending(static field => field.Score)
            .ThenByDescending(static field => field.CoveragePercent)
            .ThenBy(static field => field.Selector, StringComparer.Ordinal)
            .Take(10)
            .ToArray();
        EnsureUniquePropertyNames(ranked);
        return ranked;
    }

    /// <summary>
    /// Turns numbered siblings into one multi-value field when their number clearly changes between items. Tags or
    /// contributors form a list, while table cells and siblings with at most an optional last one stay separate columns.
    /// </summary>
    private static void MergeRepeatedSiblingFields(
        Dictionary<string, FieldAccumulator> fields,
        IReadOnlyList<IElement> items,
        int sampleItemCount,
        Uri? baseUri,
        HtmlDomIndex index) {
        List<IGrouping<(string Selector, string Attribute), KeyValuePair<string, FieldAccumulator>>> groups = fields
            .Where(static field => TrailingPosition.IsMatch(field.Value.Selector))
            .GroupBy(static field => (TrailingPosition.Replace(field.Value.Selector, string.Empty), field.Value.Attribute))
            .Where(static group => group.Skip(1).Any())
            .ToList();
        foreach (IGrouping<(string Selector, string Attribute), KeyValuePair<string, FieldAccumulator>> group in groups) {
            IElement sibling = group.First().Value.Element;
            if (sibling.LocalName is "td" or "th") continue;
            // Every position in the same number of items means the count never changes, which avoids a query per group.
            if (!fields.ContainsKey(group.Key.Selector + "\n" + group.Key.Attribute)
                && group.Select(static field => field.Value.ItemMatchCount).Distinct().Count() == 1) continue;
            FieldAccumulator merged = new(group.Key.Selector, group.Key.Attribute, group.First().Value.Element);
            List<int> siblingCounts = new();
            for (int itemIndex = 0; itemIndex < sampleItemCount; itemIndex++) {
                IElement item = items[itemIndex];
                int matchCount = 0;
                int siblingCount = 0;
                foreach (IElement element in index.Select(item, merged.Selector) ?? Array.Empty<IElement>()) {
                    // An empty value is still a sibling, so it does not make the count look like it varies.
                    siblingCount++;
                    FieldObservation? observation = CreateFieldObservations(item, element, baseUri, index)
                        .FirstOrDefault(candidate => candidate.Attribute.Equals(merged.Attribute, StringComparison.Ordinal));
                    if (observation == null) continue;
                    matchCount++;
                    merged.AnyElementHasChildren |= element.Children.Length > 0;
                    if (merged.SampleValues.Count < 5
                        && !merged.SampleValues.Contains(observation.Value, StringComparer.Ordinal)) {
                        merged.SampleValues.Add(observation.Value);
                    }
                }

                if (siblingCount > 0) siblingCounts.Add(siblingCount);
                if (matchCount == 0) continue;
                merged.ItemMatchCount++;
                merged.TotalMatchCount += matchCount;
                merged.MultiplePerItem |= matchCount > 1;
            }

            int distinctCounts = siblingCounts.Distinct().Count();
            bool usuallyRepeats = siblingCounts.Count(static count => count > 1) >= siblingCounts.Count * 0.8;
            if (distinctCounts < 2 || (distinctCounts == 2 && usuallyRepeats)) continue;
            merged.IsSiblingList = true;
            foreach (KeyValuePair<string, FieldAccumulator> field in group) fields.Remove(field.Key);
            fields[merged.Selector + "\n" + merged.Attribute] = merged;
        }
    }

    private static IEnumerable<FieldObservation> CreateFieldObservations(
        IElement item,
        IElement element,
        Uri? baseUri,
        HtmlDomIndex index,
        bool completeStructuralEvidence = false) {
        bool isLink = element.LocalName.Equals("a", StringComparison.OrdinalIgnoreCase)
            && element.HasAttribute("href");
        string? mediaAttribute = MediaSourceAttributes.FirstOrDefault(attribute =>
            !string.IsNullOrWhiteSpace(element.GetAttribute(attribute)));
        bool isMedia = mediaAttribute != null
            && (element.LocalName.Equals("img", StringComparison.OrdinalIgnoreCase)
                || element.LocalName.Equals("source", StringComparison.OrdinalIgnoreCase)
                || element.LocalName.Equals("video", StringComparison.OrdinalIgnoreCase));
        string text = IsSemanticTextElement(element) ? index.GetText(element) : string.Empty;
        bool semanticText = text.Length > 0
            && (completeStructuralEvidence || text.Length <= 240);

        if (!isLink && !isMedia && !semanticText) {
            yield break;
        }

        string selector = BuildRelativeSelector(item, element, index);
        if (selector.Length == 0) {
            yield break;
        }

        if (isLink) {
            string link = ResolveUrl(element.GetAttribute("href") ?? string.Empty, baseUri);
            if (link.Length > 0) {
                yield return new FieldObservation(selector, "href", link);
            }
        }

        if (isMedia) {
            string media = element.GetAttribute(mediaAttribute!) ?? string.Empty;
            if (SourceSetAttributes.Contains(mediaAttribute!, StringComparer.OrdinalIgnoreCase)) {
                media = HtmlImageCandidateParser.GetBestSourceSetSource(media);
            }

            media = ResolveUrl(media, baseUri);
            if (media.Length > 0) {
                yield return new FieldObservation(selector, mediaAttribute!, media);
            }
        }

        if (semanticText) {
            yield return new FieldObservation(selector, string.Empty, text);
        }
    }

    private static bool IsSemanticTextElement(IElement element) {
        if (new[] { "a", "h1", "h2", "h3", "h4", "h5", "h6", "p", "span", "strong", "em", "time", "data", "dd", "dt" }
            .Contains(element.LocalName, StringComparer.OrdinalIgnoreCase)) {
            return true;
        }

        return element.Children.Length == 0 && element.ClassList.Length > 0;
    }

    private static string BuildRelativeSelector(IElement item, IElement element, HtmlDomIndex index) {
        string local = index.GetLocalSelector(element);
        if (!index.IsValidSelector(local)) return string.Empty;
        if (index.HasAtMost(item, local, 1)) return local;

        IElement? parent = element.ParentElement;
        int depth = 0;
        while (parent != null && !ReferenceEquals(parent, item) && depth < 3) {
            string parentSelector = index.GetLocalSelector(parent);
            if (!index.IsValidSelector(parentSelector)) return local;
            if (index.HasAtMost(item, local, 1, candidate => HasMatchingAncestor(candidate, parentSelector, index))) {
                return parentSelector + " " + local;
            }

            parent = parent.ParentElement;
            depth++;
        }

        return BuildPositionalSelector(item, element, index) ?? local;
    }

    private static bool HasMatchingAncestor(IElement element, string selector, HtmlDomIndex index) {
        for (IElement? ancestor = element.ParentElement; ancestor != null; ancestor = ancestor.ParentElement) {
            if (index.Matches(ancestor, selector)) return true;
        }

        return false;
    }

    private static string? BuildPositionalSelector(IElement item, IElement element, HtmlDomIndex index) {
        // Innermost segment first, so a candidate's own parents can be checked in the same order.
        List<(string Selector, int Position)> segments = new();
        string elementSelector = index.GetLocalSelector(element);
        for (IElement? current = element;
             current != null && !ReferenceEquals(current, item) && segments.Count < 4;
             current = current.ParentElement) {
            string local = index.GetLocalSelector(current);
            if (!index.IsValidSelector(local)) return null;
            segments.Add((local, index.GetPositionOfType(current)));
            if (index.HasAtMost(item, elementSelector, 1, candidate => MatchesPath(candidate, segments, index))) {
                return string.Join(
                    " > ",
                    segments.AsEnumerable().Reverse().Select(static segment => segment.Position == 0
                        ? segment.Selector
                        : $"{segment.Selector}:nth-of-type({segment.Position})"));
            }
        }

        return null;
    }

    private static bool MatchesPath(IElement element, List<(string Selector, int Position)> segments, HtmlDomIndex index) {
        IElement? current = element;
        foreach ((string selector, int position) in segments) {
            // The position is much cheaper to check and rules out nearly every candidate in a long list.
            if (current == null
                || (position != 0 && Math.Max(index.GetPositionOfType(current), 1) != position)
                || !index.Matches(current, selector)) {
                return false;
            }

            current = current.ParentElement;
        }

        return true;
    }

    internal static string BuildLocalSelector(IElement element, bool includeSemanticAttribute) {
        StringBuilder builder = new(element.LocalName);
        int classCount = 0;
        foreach (string className in element.ClassList) {
            if (!SafeCssIdentifier.IsMatch(className) || IsUnstableClass(className)) {
                continue;
            }

            builder.Append('.').Append(className);
            classCount++;
            if (classCount == 4) {
                break;
            }
        }

        if (includeSemanticAttribute) {
            foreach (string attributeName in SemanticAttributes) {
                string? value = element.GetAttribute(attributeName);
                // Quotes, backslashes and line breaks would need CSS string escaping; skip them instead.
                if (string.IsNullOrWhiteSpace(value) || value!.Length > 80 || value.IndexOfAny(UnquotableValueCharacters) >= 0) {
                    continue;
                }

                builder.Append('[').Append(attributeName).Append("='").Append(value).Append("']");
                break;
            }
        }

        return builder.ToString();
    }

    private static IEnumerable<string> BuildCandidateSelectors(IElement element) {
        yield return element.LocalName;
        foreach (string className in element.ClassList) {
            if (SafeCssIdentifier.IsMatch(className) && !IsUnstableClass(className)) {
                yield return element.LocalName + "." + className;
            }
        }

        string complete = BuildLocalSelector(element, includeSemanticAttribute: false);
        if (!complete.Equals(element.LocalName, StringComparison.Ordinal)) {
            yield return complete;
        }
    }

    internal static bool IsUnstableClass(string className) =>
        className.Equals("active", StringComparison.OrdinalIgnoreCase)
        || className.Equals("selected", StringComparison.OrdinalIgnoreCase)
        || className.Equals("current", StringComparison.OrdinalIgnoreCase)
        || className.Equals("first", StringComparison.OrdinalIgnoreCase)
        || className.Equals("last", StringComparison.OrdinalIgnoreCase)
        || className.Equals("odd", StringComparison.OrdinalIgnoreCase)
        || className.Equals("even", StringComparison.OrdinalIgnoreCase);

    private static int ScoreCollection(
        IReadOnlyList<IElement> items,
        IReadOnlyList<HtmlDomSelectorFieldCandidate> fields,
        string query,
        string candidateSelector,
        HtmlDomIndex index,
        bool structuralOnly = false) {
        // Saved recipes own count bounds separately from structural confidence.
        int score = (structuralOnly ? 35 : Math.Min(items.Count * 5, 35)) + Math.Min(fields.Count * 8, 48);
        if (fields.Any(static field => field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase))) score += 15;
        if (fields.Any(static field => ContainsSemanticToken(field.Selector, "title", "name", "heading"))) score += 15;
        if (fields.Any(static field => ContainsSemanticToken(field.Selector, "price", "amount", "cost"))) score += 15;
        if (HasExactSelectorClass(candidateSelector, "product", "card", "item")) {
            score += 16;
        } else if (ContainsSemanticToken(candidateSelector, "product", "card", "item", "result", "listing")) {
            score += 8;
        }
        if (ContainsSemanticToken(candidateSelector, "grid", "column", "col-")) score -= 10;
        if (candidateSelector.Equals(items[0].LocalName, StringComparison.Ordinal)) score -= 5;
        // Discovery keeps only collections with a matching item when a query is set.
        if (query.Length > 0) score += 20;
        if (items.Any(index.IsInsideNavigation)) score -= 30;
        if (!structuralOnly && items.Count > 100) score -= 20;
        return score;
    }

    private static bool HasExactSelectorClass(string selector, params string[] classNames) =>
        selector.Split('.')
            .Skip(1)
            .Any(part => classNames.Contains(part, StringComparer.OrdinalIgnoreCase));

    private static string BuildCollectionReason(
        IReadOnlyList<IElement> items,
        IReadOnlyList<HtmlDomSelectorFieldCandidate> fields,
        string query,
        HtmlDomIndex index) {
        List<string> reasons = new() {
            $"{items.Count} repeated elements",
            $"{fields.Count} likely fields"
        };
        int links = fields.Count(static field => field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase));
        if (links > 0) reasons.Add($"{links} link field(s)");
        if (query.Length > 0) reasons.Add($"matches query '{query}'");
        if (items.Any(index.IsInsideNavigation)) reasons.Add("inside navigation, ranked lower");
        return string.Join("; ", reasons) + ".";
    }

    private static bool ElementOrDescendantMatchesQuery(IElement element, string query) {
        if (element.TextContent.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) {
            return true;
        }

        return new[] { element }
            .Concat(element.QuerySelectorAll("*"))
            .SelectMany(static current => current.Attributes)
            .Any(attribute =>
                attribute.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || attribute.Value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static string BuildPropertyName(FieldAccumulator field) {
        if (field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase)) {
            if (ContainsSemanticToken(field.Selector, "product", "detail", "overlay", "canonical")) return "ProductLink";
            if (ContainsSemanticToken(field.Selector, "brand", "manufacturer")) return "BrandLink";
            if (ContainsSemanticToken(field.Selector, "image", "figure", "photo", "thumbnail")) return "ImageLink";
            return "Link";
        }

        if (field.Element.LocalName.Equals("a", StringComparison.OrdinalIgnoreCase)) {
            return "LinkText";
        }

        if (MediaSourceAttributes.Contains(field.Attribute, StringComparer.OrdinalIgnoreCase)) {
            return "Image";
        }

        string? dataType = field.Element.GetAttribute("data-type");
        if (!string.IsNullOrWhiteSpace(dataType)
            && ContainsSemanticToken(field.Selector, "price", "amount", "cost", "value")) {
            return ToPascalCase(dataType!) + "Price";
        }

        if (Regex.IsMatch(field.Element.LocalName, "^h[1-6]$", RegexOptions.IgnoreCase)) {
            return "Title";
        }

        if (ContainsSemanticToken(field.Selector, "price", "amount", "cost")) {
            return "Price";
        }

        string semantic = field.Element.GetAttribute("itemprop")
            ?? field.Element.GetAttribute("name")
            ?? field.Element.ClassList.FirstOrDefault(className =>
                ContainsSemanticToken(className, "title", "name", "price", "amount", "date", "time", "stock", "value"))
            ?? field.Element.ClassList.FirstOrDefault()
            ?? field.Element.LocalName;
        string[] parts = PropertyTokenSplit.Split(semantic)
            .Where(static part => part.Length > 0)
            .Where(static part => !part.Equals("product", StringComparison.OrdinalIgnoreCase))
            .Where(static part => !part.Equals("card", StringComparison.OrdinalIgnoreCase))
            .Where(static part => !part.Equals("inner", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (parts.Length == 0) {
            return "Value";
        }

        return string.Concat(parts.Select(static part =>
            char.ToUpperInvariant(part[0]) + (part.Length > 1 ? part.Substring(1) : string.Empty)));
    }

    private static string ToPascalCase(string value) {
        string[] parts = PropertyTokenSplit.Split(value ?? string.Empty)
            .Where(static part => part.Length > 0)
            .ToArray();
        return parts.Length == 0
            ? "Value"
            : string.Concat(parts.Select(static part =>
                char.ToUpperInvariant(part[0]) + (part.Length > 1 ? part.Substring(1) : string.Empty)));
    }

    private static bool ContainsSemanticToken(string value, params string[] tokens) =>
        tokens.Any(token => value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);

    private static Uri? GetEffectiveBaseUri(IDocument document, Uri? baseUri) {
        string? baseHref = document.QuerySelector("base[href]")?.GetAttribute("href");
        if (string.IsNullOrWhiteSpace(baseHref)) {
            return baseUri;
        }

        if (!Uri.TryCreate(baseHref, UriKind.RelativeOrAbsolute, out Uri? parsed)) {
            return baseUri;
        }

        if (parsed!.IsAbsoluteUri) {
            return parsed;
        }

        return baseUri == null ? null : new Uri(baseUri, parsed);
    }

    private static string ResolveUrl(string value, Uri? baseUri) {
        string normalized = (value ?? string.Empty).Trim();
        if (normalized.Length == 0 || baseUri == null) {
            return normalized;
        }

        if (!Uri.TryCreate(normalized, UriKind.RelativeOrAbsolute, out Uri? parsed)) return normalized;
        if (parsed!.IsAbsoluteUri) return parsed.ToString();
        // Pages contain links such as "//" that cannot be combined with a base URL.
        return Uri.TryCreate(baseUri, parsed, out Uri? resolved) ? resolved!.ToString() : normalized;
    }

    internal static string NormalizeWhitespace(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : Regex.Replace(value, @"\s+", " ").Trim();

    private sealed class FieldObservation {
        internal FieldObservation(string selector, string attribute, string value) {
            Selector = selector;
            Attribute = attribute;
            Value = value;
        }

        internal string Selector { get; }
        internal string Attribute { get; }
        internal string Value { get; }
    }

    private sealed class FieldAccumulator {
        internal bool AnyElementHasChildren { get; set; }
        internal FieldAccumulator(string selector, string attribute, IElement element) {
            Selector = selector;
            Attribute = attribute;
            Element = element;
        }

        internal string Selector { get; }
        internal string Attribute { get; }
        internal IElement Element { get; }
        internal int ItemMatchCount { get; set; }
        internal int TotalMatchCount { get; set; }
        internal bool MultiplePerItem { get; set; }
        internal bool IsSiblingList { get; set; }
        internal List<string> SampleValues { get; } = new();
    }
}
