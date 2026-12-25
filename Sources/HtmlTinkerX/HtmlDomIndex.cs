using AngleSharp.Dom;
using System;
using System.Collections;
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
    private readonly int[] _parents;
    private readonly Dictionary<string, SelectorMatches?> _matches = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Selector, string Ancestor), int[]> _matchesUnder = new();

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
        _parents = new int[count];
        Dictionary<int, int> lastChildren = new();
        Dictionary<(int Parent, int TagPath), int> lastOfType = new();
        Dictionary<(int Parent, string Tag), int> tagPaths = new();

        for (int position = 0; position < count; position++) {
            IElement element = _elements[position];
            _positions[element] = position;
            _lastDescendant[position] = position;
            int parent = element.ParentElement != null && _positions.TryGetValue(element.ParentElement, out int known) ? known : -1;
            _parents[position] = parent;
            _previousSiblings[position] = parent >= 0 && lastChildren.TryGetValue(parent, out int previous) ? previous : -1;
            if (parent >= 0) lastChildren[parent] = position;
            _insideNavigation[position] = IsNavigation(element) || (parent >= 0 && _insideNavigation[parent]);
            (int Parent, string Tag) path = (parent >= 0 ? _tagPaths[parent] : -1, element.LocalName);
            if (!tagPaths.TryGetValue(path, out int pathId)) {
                pathId = tagPaths.Count;
                tagPaths.Add(path, pathId);
            }

            _tagPaths[position] = pathId;
            if (parent < 0) continue;
            // An only child of its type keeps zero until a second one turns up.
            if (lastOfType.TryGetValue((parent, pathId), out int sameType)) {
                if (_typePositions[sameType] == 0) _typePositions[sameType] = 1;
                _typePositions[position] = _typePositions[sameType] + 1;
            }

            lastOfType[(parent, pathId)] = position;
        }

        for (int position = count - 1; position > 0; position--) {
            int parent = _parents[position];
            if (parent >= 0) _lastDescendant[parent] = Math.Max(_lastDescendant[parent], _lastDescendant[position]);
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
        return _text[position] ??= HtmlTextUtility.NormalizeWhitespace(element.TextContent);
    }

    /// <summary>Tag, class and identity-attribute selector for one element.</summary>
    internal string GetLocalSelector(IElement element) {
        int position = _positions[element];
        return _localSelectors[position] ??= HtmlDomExtraction.BuildLocalSelector(element, includeSemanticAttribute: true);
    }

    /// <summary>One-based position among siblings with the same tag, or zero when there are no such siblings.</summary>
    internal int GetPositionOfType(IElement element) => _typePositions[_positions[element]];

    /// <summary>Whether the selector could be evaluated.</summary>
    internal bool IsValidSelector(string selector) => GetMatches(selector) != null;

    /// <summary>Descendants of an item that match a selector. Returns null for an invalid selector.</summary>
    internal IReadOnlyList<IElement>? Select(IElement item, string selector) {
        int[]? matches = GetMatches(selector)?.Positions;
        if (matches == null) return null;
        GetRange(item, matches, out int from, out int to);
        IElement[] result = new IElement[to - from];
        for (int index = 0; index < result.Length; index++) result[index] = _elements[matches[from + index]];
        return result;
    }

    /// <summary>First descendant of an item that matches a selector.</summary>
    internal IElement? First(IElement item, string selector) {
        int[]? matches = GetMatches(selector)?.Positions;
        if (matches == null) return null;
        GetRange(item, matches, out int from, out int to);
        return from < to ? _elements[matches[from]] : null;
    }

    /// <summary>Whether at most one descendant of an item matches a valid selector.</summary>
    internal bool IsUnique(IElement item, string selector) => HasAtMostOne(item, GetMatches(selector)!.Positions);

    /// <summary>Whether at most one descendant of an item matches a valid selector and is somewhere under a match of another.</summary>
    internal bool IsUniqueUnder(IElement item, string selector, string ancestorSelector) {
        if (!_matchesUnder.TryGetValue((selector, ancestorSelector), out int[]? positions)) {
            bool[] covered = new bool[_elements.Length];
            foreach (int ancestor in GetMatches(ancestorSelector)!.Positions) {
                // Descendants are contiguous, so a range that has been marked already is not walked again.
                for (int position = _lastDescendant[ancestor]; position > ancestor && !covered[position]; position--) covered[position] = true;
            }

            positions = Array.FindAll(GetMatches(selector)!.Positions, position => covered[position]);
            _matchesUnder.Add((selector, ancestorSelector), positions);
        }

        return HasAtMostOne(item, positions);
    }

    /// <summary>
    /// Whether at most one descendant of an item matches a path of valid selectors. The path starts with the element and
    /// continues with its parents. A position of zero accepts any position among siblings with the same tag.
    /// </summary>
    internal bool IsUniquePath(IElement item, IReadOnlyList<(string Selector, int Position)> path) {
        SelectorMatches[] matches = path.Select(segment => GetMatches(segment.Selector)!).ToArray();
        int[] candidates = matches[0].Positions;
        GetRange(item, candidates, out int from, out int to);
        bool found = false;
        for (int index = from; index < to; index++) {
            int current = candidates[index];
            int segment = 0;
            while (segment < matches.Length && current >= 0
                // The position is much cheaper to check and rules out nearly every candidate in a long list.
                && (path[segment].Position == 0 || Math.Max(_typePositions[current], 1) == path[segment].Position)
                && matches[segment].Contains(current)) {
                current = _parents[current];
                segment++;
            }

            if (segment < matches.Length) continue;
            if (found) return false;
            found = true;
        }

        return true;
    }

    internal bool Matches(IElement element, string selector) => GetMatches(selector)?.Contains(_positions[element]) == true;

    private SelectorMatches? GetMatches(string selector) {
        if (_matches.TryGetValue(selector, out SelectorMatches? known)) return known;
        SelectorMatches? result;
        try {
            result = new SelectorMatches(Document.QuerySelectorAll(selector).Select(element => _positions[element]).ToArray(), _elements.Length);
        } catch (Exception exception) when (exception is DomException or ArgumentException) {
            result = null;
        }

        _matches[selector] = result;
        return result;
    }

    private bool HasAtMostOne(IElement item, int[] matches) {
        int position = _positions[item];
        int second = LowerBound(matches, position + 1) + 1;
        return second >= matches.Length || matches[second] > _lastDescendant[position];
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

    /// <summary>Sorted positions of the elements that match one selector.</summary>
    private sealed class SelectorMatches {
        private readonly BitArray? _lookup;

        internal SelectorMatches(int[] positions, int elementCount) {
            Positions = positions;
            if (positions.Length <= 16) return;
            _lookup = new BitArray(elementCount);
            foreach (int position in positions) _lookup[position] = true;
        }

        internal int[] Positions { get; }

        internal bool Contains(int position) => _lookup?[position] ?? Array.IndexOf(Positions, position) >= 0;
    }

    private sealed class ElementReferenceComparer : IEqualityComparer<IElement> {
        internal static readonly ElementReferenceComparer Instance = new();
        public bool Equals(IElement? x, IElement? y) => ReferenceEquals(x, y);
        public int GetHashCode(IElement obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
