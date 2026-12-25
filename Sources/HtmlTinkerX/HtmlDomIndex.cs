using AngleSharp.Dom;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace HtmlTinkerX;

/// <summary>
/// Read-only lookup over one parsed document. Elements are numbered in document order, so the
/// descendants of an element form one contiguous range and repeated structure analysis can reuse
/// a single selector evaluation for every item instead of querying each item again.
/// The document must not change while the index is in use.
/// </summary>
internal sealed class HtmlDomIndex {
    private readonly IElement[] _elements;
    private readonly int[] _lastDescendant;
    private readonly bool[] _insideNavigation;
    private readonly string?[] _text;
    private readonly string?[] _localSelectors;
    private readonly int[] _typePositions;
    private readonly int[] _tagPaths;
    private readonly int[] _previousSiblings;
    private readonly Dictionary<IElement, int> _positions;
    private readonly Dictionary<string, int[]?> _matches = new(StringComparer.Ordinal);

    internal HtmlDomIndex(IDocument document) {
        Document = document;
        _elements = document.QuerySelectorAll("*").ToArray();
        int count = _elements.Length;
        _positions = new Dictionary<IElement, int>(count, ElementReferenceComparer.Instance);
        _lastDescendant = new int[count];
        _insideNavigation = new bool[count];
        _text = new string?[count];
        _localSelectors = new string?[count];
        _typePositions = new int[count];
        _tagPaths = new int[count];
        _previousSiblings = new int[count];
        Dictionary<int, int> lastChildren = new();
        Dictionary<(int Parent, string Tag), int> tagPaths = new();

        for (int position = 0; position < count; position++) {
            IElement element = _elements[position];
            _positions[element] = position;
            _lastDescendant[position] = position;
            int parent = element.ParentElement != null && _positions.TryGetValue(element.ParentElement, out int known) ? known : -1;
            _previousSiblings[position] = parent >= 0 && lastChildren.TryGetValue(parent, out int previous) ? previous : -1;
            if (parent >= 0) lastChildren[parent] = position;
            _insideNavigation[position] = IsNavigation(element) || (parent >= 0 && _insideNavigation[parent]);
            (int Parent, string Tag) path = (parent >= 0 ? _tagPaths[parent] : -1, element.LocalName);
            if (!tagPaths.TryGetValue(path, out int pathId)) {
                pathId = tagPaths.Count;
                tagPaths.Add(path, pathId);
            }

            _tagPaths[position] = pathId;
        }

        for (int position = count - 1; position > 0; position--) {
            IElement? parentElement = _elements[position].ParentElement;
            if (parentElement != null && _positions.TryGetValue(parentElement, out int parent)) {
                _lastDescendant[parent] = Math.Max(_lastDescendant[parent], _lastDescendant[position]);
            }
        }
    }

    internal IDocument Document { get; }

    internal int GetPosition(IElement element) => _positions[element];

    /// <summary>Element that follows directly under the same parent.</summary>
    internal IElement? GetNextSibling(IElement element) {
        int position = _positions[element];
        int next = _lastDescendant[position] + 1;
        return next < _elements.Length && _previousSiblings[next] == position ? _elements[next] : null;
    }

    /// <summary>Element that comes directly before under the same parent.</summary>
    internal IElement? GetPreviousSibling(IElement element) {
        int previous = _previousSiblings[_positions[element]];
        return previous >= 0 ? _elements[previous] : null;
    }

    /// <summary>All descendant elements in document order, without the element itself.</summary>
    internal ArraySegment<IElement> GetDescendants(IElement element) {
        int position = _positions[element];
        return new ArraySegment<IElement>(_elements, position + 1, _lastDescendant[position] - position);
    }

    /// <summary>Whether an element is the container itself or one of its descendants.</summary>
    internal bool Contains(IElement container, IElement element) {
        int start = _positions[container];
        int position = _positions[element];
        return position >= start && position <= _lastDescendant[start];
    }

    /// <summary>Whether the container or one of its descendants is at one of the sorted positions.</summary>
    internal bool ContainsAny(IElement container, int[] sortedPositions) {
        int start = _positions[container];
        int found = LowerBound(sortedPositions, start);
        return found < sortedPositions.Length && sortedPositions[found] <= _lastDescendant[start];
    }

    internal bool IsInsideNavigation(IElement element) => _insideNavigation[_positions[element]];

    /// <summary>Whether two elements have the same tag and the same ancestor tags.</summary>
    internal bool HasSameTagPath(IElement left, IElement right) => _tagPaths[_positions[left]] == _tagPaths[_positions[right]];

    /// <summary>Whitespace-normalized text content.</summary>
    internal string GetText(IElement element) {
        int position = _positions[element];
        return _text[position] ??= HtmlDomExtraction.NormalizeWhitespace(element.TextContent);
    }

    /// <summary>Tag, class and identity-attribute selector for one element.</summary>
    internal string GetLocalSelector(IElement element) {
        int position = _positions[element];
        return _localSelectors[position] ??= HtmlDomExtraction.BuildLocalSelector(element, includeSemanticAttribute: true);
    }

    /// <summary>One-based position among siblings with the same tag, or zero when there are no such siblings.</summary>
    internal int GetPositionOfType(IElement element) {
        int position = _positions[element];
        if (_typePositions[position] != 0) return Math.Max(_typePositions[position], 0);

        IElement? parent = element.ParentElement;
        if (parent == null) return 0;
        foreach (IGrouping<string, IElement> group in parent.Children.GroupBy(
                     static child => child.LocalName, StringComparer.OrdinalIgnoreCase)) {
            IElement[] siblings = group.ToArray();
            for (int index = 0; index < siblings.Length; index++) {
                _typePositions[_positions[siblings[index]]] = siblings.Length == 1 ? -1 : index + 1;
            }
        }

        return Math.Max(_typePositions[position], 0);
    }

    /// <summary>Whether the selector could be evaluated.</summary>
    internal bool IsValidSelector(string selector) => GetMatches(selector) != null;

    /// <summary>Descendants of an item that match a selector. Returns null for an invalid selector.</summary>
    internal IReadOnlyList<IElement>? Select(IElement item, string selector) {
        int[]? matches = GetMatches(selector);
        if (matches == null) return null;
        GetRange(item, matches, out int from, out int to);
        IElement[] result = new IElement[to - from];
        for (int index = 0; index < result.Length; index++) result[index] = _elements[matches[from + index]];
        return result;
    }

    /// <summary>First descendant of an item that matches a selector.</summary>
    internal IElement? First(IElement item, string selector) {
        int[]? matches = GetMatches(selector);
        if (matches == null) return null;
        GetRange(item, matches, out int from, out int to);
        return from < to ? _elements[matches[from]] : null;
    }

    /// <summary>
    /// Whether at most <paramref name="maximum"/> descendants of an item match a selector and an extra condition.
    /// The selector must be valid.
    /// </summary>
    internal bool HasAtMost(IElement item, string selector, int maximum, Func<IElement, bool>? condition = null) {
        int[] matches = GetMatches(selector)!;
        GetRange(item, matches, out int from, out int to);
        if (condition == null) return to - from <= maximum;
        int count = 0;
        for (int index = from; index < to; index++) {
            if (condition(_elements[matches[index]]) && ++count > maximum) return false;
        }

        return true;
    }

    internal bool Matches(IElement element, string selector) {
        int[]? matches = GetMatches(selector);
        return matches != null && Array.BinarySearch(matches, _positions[element]) >= 0;
    }

    private int[]? GetMatches(string selector) {
        if (_matches.TryGetValue(selector, out int[]? known)) return known;
        int[]? result;
        try {
            result = Document.QuerySelectorAll(selector).Select(element => _positions[element]).ToArray();
        } catch (Exception exception) when (exception is DomException or ArgumentException) {
            result = null;
        }

        _matches[selector] = result;
        return result;
    }

    private void GetRange(IElement item, int[] matches, out int from, out int to) {
        int position = _positions[item];
        from = LowerBound(matches, position + 1);
        to = LowerBound(matches, _lastDescendant[position] + 1);
    }

    private static int LowerBound(int[] values, int value) {
        int index = Array.BinarySearch(values, value);
        return index >= 0 ? index : ~index;
    }

    private static bool IsNavigation(IElement element) =>
        element.LocalName.Equals("nav", StringComparison.OrdinalIgnoreCase)
        || element.LocalName.Equals("header", StringComparison.OrdinalIgnoreCase)
        || element.GetAttribute("role")?.Equals("navigation", StringComparison.OrdinalIgnoreCase) == true;

    private sealed class ElementReferenceComparer : IEqualityComparer<IElement> {
        internal static readonly ElementReferenceComparer Instance = new();
        public bool Equals(IElement? x, IElement? y) => ReferenceEquals(x, y);
        public int GetHashCode(IElement obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
