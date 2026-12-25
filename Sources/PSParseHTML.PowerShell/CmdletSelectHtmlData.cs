using HtmlAgilityPack;
using HtmlTinkerX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Net.Http;
using System.Threading.Tasks;

namespace PSParseHTML.PowerShell;

/// <summary>Selects normalized structured data, links, assets, tokens, forms, and app state from HTML.</summary>
/// <example>
///   <summary>Extract every product by describing one you can see, without writing selectors</summary>
///   <code>
/// Select-HtmlData -Url https://books.toscrape.com -Example @{
///     Title = 'A Light in the Attic'
///     Price = 51.77
/// }
///   </code>
///   <para>The values identify one record on the page. Every similar record is returned. Price is a decimal because the example is a number.</para>
/// </example>
/// <example>
///   <summary>Save what an example taught and run it again later</summary>
///   <code>
/// Find-HtmlSelector -Url $url -Example @{ Title = 'A Light in the Attic'; Price = 51.77 } | Export-HtmlExtractionRecipe -Path .\books.json
/// Select-HtmlData -Url $url -Recipe .\books.json
///   </code>
/// </example>
/// <example>
///   <summary>Extract every supported data family from a page</summary>
///   <code>Select-HtmlData -Url https://example.org -BaseUrl https://example.org</code>
/// </example>
/// <example>
///   <summary>Extract only SEO and schema data from static HTML</summary>
///   <code>Select-HtmlData -Content $html -Kind JsonLd,OpenGraph,Meta,Microdata</code>
/// </example>
/// <example>
///   <summary>Inspect a selected HtmlAgilityPack node</summary>
///   <code>Select-HtmlNode -Content $html -XPath '//head' | Select-HtmlData -Kind HeadLink,Meta</code>
/// </example>
/// <example>
///   <summary>Convert repeated product cards into PowerShell objects with CSS selectors</summary>
///   <code>
/// Select-HtmlData -Url https://example.org/products -ItemSelector '.product-card' -Property @{
///     Name = '.product-title'
///     Price = '.product-price'
///     Link = 'a::attr(href)'
/// }
///   </code>
/// </example>
/// <example>
///   <summary>Extract typed prices and require non-empty product names</summary>
///   <code>
/// Select-HtmlData -Content $html -ItemSelector '.product-card' -Property @{
///     Name = @{ Selector = '.product-title'; Required = $true; TreatEmptyAsMissing = $true }
///     Price = @{ Selector = '.product-price'; DataType = [decimal]; Culture = 'pl-PL' }
/// }
///   </code>
///   <para>Price values such as 1234,50 become decimal values. Invalid prices and missing names raise an error identifying the field and item.</para>
/// </example>
/// <example>
///   <summary>Inspect extraction quality and require a non-empty dataset</summary>
///   <code>
/// $report = Select-HtmlData -Content $html -ItemSelector '.product-card' -Property @{
///     Name = @{ Selector = '.product-title'; Required = $true }
///     Price = @{ Selector = '.product-price'; DataType = [decimal]; MaximumValueCount = 1 }
/// } -AsExtractionReport -MinimumItemCount 1
/// $report.IsValid
/// $report.Fields
///   </code>
///   <para>Missing required fields, invalid values, and count changes are reported. Inspect IsValid before accepting Records; fields with data errors contain null.</para>
/// </example>
[Cmdlet(VerbsCommon.Select, "HtmlData", DefaultParameterSetName = ParameterSetNode)]
[OutputType(typeof(HtmlDataItem), typeof(PSObject), typeof(HtmlDomExtractionReport))]
public sealed class CmdletSelectHtmlData : AsyncUrlCmdlet {
    private const string ParameterSetContent = "Content";
    private const string ParameterSetFile = "File";
    private const string ParameterSetNode = "Node";
    private const string ParameterSetUrl = "Url";
    private Uri? _effectiveUrl;

    /// <summary>HTML content to inspect.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSetContent, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrEmpty]
    public string Content { get; set; } = string.Empty;

    /// <summary>Path to an HTML file.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSetFile)]
    [Alias("File")]
    [ValidateNotNullOrEmpty]
    public string Path { get; set; } = string.Empty;

    /// <summary>HtmlAgilityPack node or document to inspect.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSetNode, ValueFromPipeline = true, Position = 0)]
    [Alias("Node", "InputObject")]
    public object HtmlNode { get; set; } = null!;

    /// <summary>URL of an HTML page to download and inspect.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSetUrl)]
    [Alias("Uri")]
    public Uri Url { get; set; } = null!;

    /// <summary>Data families to include. Supported values include JsonLd, Microdata, OpenGraph, Meta, HeadLink, AppState, ScriptData, Token, Form, Link, and Asset.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    [ArgumentCompleter(typeof(HtmlDataKindCompleter))]
    public string[]? Kind { get; set; }

    /// <summary>CSS selector matching each repeated item to convert into a PowerShell object.</summary>
    [Parameter]
    public string? ItemSelector { get; set; }

    /// <summary>
    /// Property-to-selector map used with <see cref="ItemSelector"/>.
    /// String values read trimmed text; a selector ending in ::text reads the element's own text and
    /// ::attr(name) reads an attribute, for example 'a::attr(href)'. A selector starting with + reads from the item's next sibling,
    /// for example '+ tr .score'. Hashtable values can specify Selector, Attribute,
    /// ValueKind, All, Required, DefaultValue, ResolveUrl, Pattern, DataType, Culture, TreatEmptyAsMissing,
    /// MinimumValueCount, or MaximumValueCount.
    /// Pattern is a regular expression applied before conversion; its first group, or the whole match, is kept.
    /// DataType accepts [string], [int], [long], [decimal], [bool], [DateTimeOffset], or an enum type.
    /// Conversion uses invariant culture by default; Culture can specify a name such as pl-PL.
    /// Required fields throw when missing. Invalid typed values report the property and item index.
    /// </summary>
    [Parameter]
    [Alias("Properties", "Field", "Fields")]
    public IDictionary? Property { get; set; }

    /// <summary>
    /// One record you can see on the page, as field names and values. The matching elements are found for you and every
    /// similar record is returned. Text, numbers, dates and URLs are supported; numbers and dates are returned as such.
    /// An array returns every value of a field, such as tags. Give a second record when one value appears in several places.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public IDictionary[]? Example { get; set; }

    /// <summary>Path to a saved DOM extraction recipe to run against this page.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? Recipe { get; set; }

    /// <summary>Return a single extraction report with records, selector provenance, and field quality checks. Requires Example, Recipe, or ItemSelector and Property.</summary>
    [Parameter]
    public SwitchParameter AsExtractionReport { get; set; }

    /// <summary>Minimum acceptable item count in an extraction report. Requires AsExtractionReport.</summary>
    [Parameter]
    [ValidateRange(0, int.MaxValue)]
    public int? MinimumItemCount { get; set; }

    /// <summary>Maximum acceptable item count in an extraction report. Requires AsExtractionReport.</summary>
    [Parameter]
    [ValidateRange(0, int.MaxValue)]
    public int? MaximumItemCount { get; set; }

    /// <summary>Base URL used to resolve relative links and assets. Defaults to Url when downloading.</summary>
    [Parameter]
    public Uri? BaseUrl { get; set; }

    /// <summary>User-Agent header used when downloading <see cref="Url"/>.</summary>
    [Parameter(ParameterSetName = ParameterSetUrl)]
    public string? UserAgent { get; set; }

    /// <summary>Additional or replacement HTTP headers used when downloading <see cref="Url"/>.</summary>
    [Parameter(ParameterSetName = ParameterSetUrl)]
    [Alias("Headers")]
    public Hashtable? Header { get; set; }

    /// <inheritdoc />
    protected override async Task ProcessRecordAsync() {
        if (!AsExtractionReport && (MinimumItemCount.HasValue || MaximumItemCount.HasValue)) {
            throw new PSArgumentException("Item-count bounds require AsExtractionReport.");
        }
        int modes = (Example != null ? 1 : 0) + (Recipe != null ? 1 : 0)
            + (!string.IsNullOrWhiteSpace(ItemSelector) || Property != null ? 1 : 0) + (Kind != null ? 1 : 0);
        if (modes > 1 && (Example != null || Recipe != null)) {
            throw new PSArgumentException("Use only one of Example, Recipe, Kind, or ItemSelector with Property.");
        }
        if (AsExtractionReport && Example == null && Recipe == null && (string.IsNullOrWhiteSpace(ItemSelector) || Property == null)) {
            throw new PSArgumentException("AsExtractionReport requires Example, Recipe, or ItemSelector and Property.");
        }
        ValidateUrlParameters(UserAgent, Header);
        string html = await ReadHtmlAsync().ConfigureAwait(false);
        Uri? baseUri = BaseUrl ?? (ParameterSetName == ParameterSetUrl ? _effectiveUrl ?? Url : null);
        if (Example != null) {
            HtmlDomCommandSource source = new() { BaseUri = BaseUrl };
            if (ParameterSetName == ParameterSetUrl) DescribeDownload(source, Url, UserAgent, Header);
            else if (ParameterSetName == ParameterSetFile) source.Path = Path.ToFullPath();
            HtmlLearnedExtraction learned = HtmlDomExtraction.LearnFromExample(
                html, HtmlDomPropertyMapConverter.ConvertExamples(Example), baseUri, source);
            WriteVerbose($"Learned {learned.ItemCount} record(s) with {learned.Confidence} confidence:{Environment.NewLine}{learned.SuggestedCommand}");
            foreach (string warning in learned.Warnings) WriteWarning(warning);
            WriteReport(HtmlDomExtraction.ExtractReport(html, learned.ItemSelector, learned.Properties, CreateReportOptions(), baseUri));
            return;
        }
        if (Recipe != null) {
            HtmlBrowserlessExtractionRecipe recipe = HtmlBrowserlessExtraction.DeserializeRecipe(
                await HtmlUtilities.ReadFileCheckedAsync(Recipe.ToFullPath()).ConfigureAwait(false));
            if (baseUri != null) recipe.PageUrl = baseUri.AbsoluteUri;
            recipe.MinimumItemCount = MinimumItemCount ?? recipe.MinimumItemCount;
            recipe.MaximumItemCount = MaximumItemCount ?? recipe.MaximumItemCount;
            HtmlBrowserlessExtractionResult result = HtmlBrowserlessExtraction.ExtractDomRecipe(recipe, html);
            if (result.DriftReport is { IsCompatible: false } drift) {
                string details = drift.ComparisonError ?? string.Join("; ", new[] {
                    $"{drift.CurrentItemCount} record(s) now, {drift.BaselineItemCount} saved",
                    drift.MissingShapes.Count > 0 ? "no longer found: " + string.Join(", ", drift.MissingShapes.Take(5)) : null,
                    drift.AddedShapes.Count > 0 ? "new: " + string.Join(", ", drift.AddedShapes.Take(5)) : null
                }.Where(static detail => detail != null));
                WriteWarning($"The page differs from the recipe's saved baseline ({details}).");
            }
            foreach (HtmlSelectorRelocationCandidate candidate in result.DriftReport?.RelocationCandidates ?? []) {
                WriteWarning($"Items may have moved to '{candidate.Selector}' ({candidate.Confidence} confidence, {candidate.MatchCount} match(es)).");
            }
            WriteReport(result.DomReport!);
            return;
        }
        bool extractionRequested = !string.IsNullOrWhiteSpace(ItemSelector) || Property != null;
        if (extractionRequested) {
            if (string.IsNullOrWhiteSpace(ItemSelector) || Property == null) {
                throw new PSArgumentException("ItemSelector and Property must be specified together.");
            }

            if (Kind != null && Kind.Length > 0) {
                throw new PSArgumentException("Kind cannot be combined with ItemSelector and Property.");
            }

            IReadOnlyDictionary<string, HtmlDomFieldDefinition> definitions =
                HtmlDomPropertyMapConverter.Convert(Property);
            if (AsExtractionReport) {
                WriteObject(HtmlDomExtraction.ExtractReport(html, ItemSelector!, definitions,
                    CreateReportOptions(), baseUri));
                return;
            }
            foreach (HtmlDomExtractionRecord record in HtmlDomExtraction.Extract(
                html,
                ItemSelector!,
                definitions,
                baseUri)) {
                WriteRecord(record);
            }

            return;
        }

        foreach (string kind in Kind ?? []) {
            if (!HtmlDataKindCompleter.Kinds.Contains(kind?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)) {
                WriteWarning($"Unknown kind '{kind}' matches nothing. Use {string.Join(", ", HtmlDataKindCompleter.Kinds)}.");
            }
        }

        WriteObject(HtmlParsingToolbox.SelectData(html, Kind, baseUri).ToArray(), true);
    }

    private HtmlDomExtractionReportOptions CreateReportOptions() =>
        new() { MinimumItemCount = MinimumItemCount, MaximumItemCount = MaximumItemCount };

    private void WriteReport(HtmlDomExtractionReport report) {
        if (AsExtractionReport) {
            WriteObject(report);
            return;
        }

        if (report.ItemCount == 0) WriteWarning($"No records match '{report.ItemSelector}'. The page layout may have changed.");
        if (report.ItemCount > 0 && (report.ItemCount < report.MinimumItemCount || report.ItemCount > report.MaximumItemCount)) {
            WriteWarning($"{report.ItemCount} record(s) found, expected {report.MinimumItemCount?.ToString() ?? "0"} to {report.MaximumItemCount?.ToString() ?? "any number"}.");
        }
        if (report.InvalidFieldCount > 0) {
            WriteWarning($"{report.InvalidFieldCount} field value(s) could not be read and are empty. Use -AsExtractionReport to see them.");
        }
        foreach (HtmlDomExtractionRecord record in report.Records) WriteRecord(record);
    }

    private void WriteRecord(HtmlDomExtractionRecord record) {
        PSObject output = new();
        output.TypeNames.Insert(0, "HtmlTinkerX.HtmlDomRecord");
        foreach (KeyValuePair<string, object?> value in record.Values) {
            output.Properties.Add(new PSNoteProperty(value.Key, value.Value));
        }

        WriteObject(output);
    }

    private async Task<string> ReadHtmlAsync() {
        switch (ParameterSetName) {
            case ParameterSetFile:
                return await HtmlUtilities.ReadFileCheckedAsync(Path.ToFullPath()).ConfigureAwait(false);
            case ParameterSetUrl:
                using (HttpClient client = await CreateUrlClientAsync(UserAgent, Header).ConfigureAwait(false)) {
                    HtmlHttpTextResult result = await HtmlUtilities.GetTextWithProperEncodingAsync(
                        client,
                        Url.ToString(),
                        fetchOptions: null,
                        cancellationToken: CancelToken).ConfigureAwait(false);
                    _effectiveUrl = result.FinalUri ?? Url;
                    return result.Content;
                }
            case ParameterSetNode:
                return HtmlPipelineInput.ToHtmlMarkup(HtmlNode);
            default:
                return Content;
        }
    }
}