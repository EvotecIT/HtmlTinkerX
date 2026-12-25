using System;
using System.Collections.Generic;

namespace HtmlTinkerX;

/// <summary>
/// Repeating records and field rules worked out from example values that are visible on a page.
/// The rules are ordinary <see cref="HtmlDomFieldDefinition"/> objects, so they can be edited, extracted again with
/// <see cref="HtmlDomExtraction.Extract(string, string, IReadOnlyDictionary{string, HtmlDomFieldDefinition}, Uri?)"/>
/// or saved with <see cref="HtmlBrowserlessExtraction.CreateDomRecipe"/>.
/// </summary>
public sealed class HtmlLearnedExtraction {
    /// <summary>CSS selector matching each repeated record.</summary>
    public string ItemSelector { get; set; } = string.Empty;

    /// <summary>Number of records on the page the rules were learned from.</summary>
    public int ItemCount { get; set; }

    /// <summary>High, Medium or Low, from the number of records and how many of them have each field.</summary>
    public string Confidence { get; set; } = string.Empty;

    /// <summary>Learned fields in the order they appear on the page.</summary>
    public IReadOnlyList<HtmlLearnedField> Fields { get; set; } = Array.Empty<HtmlLearnedField>();

    /// <summary>Field rules by name, ready for extraction or a saved recipe.</summary>
    public IReadOnlyDictionary<string, HtmlDomFieldDefinition> Properties { get; set; } =
        new Dictionary<string, HtmlDomFieldDefinition>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Page URL used to resolve relative links, when known.</summary>
    public Uri? BaseUri { get; set; }

    /// <summary>What to check before relying on the rules, such as a field that most records do not have.</summary>
    public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();

    /// <summary>PowerShell command that repeats the extraction with explicit selectors.</summary>
    public string SuggestedCommand { get; set; } = string.Empty;
}

/// <summary>One field rule learned from an example value.</summary>
public sealed class HtmlLearnedField {
    /// <summary>Field name from the example.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Rule that reads the field from each record.</summary>
    public HtmlDomFieldDefinition Definition { get; set; } = new();

    /// <summary>Percentage of records with a value for this field.</summary>
    public int CoveragePercent { get; set; }
}
