using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using HtmlAgilityPack;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HtmlTinkerX;

/// <summary>
/// Provides helpers for parsing HTML content using either AngleSharp or HtmlAgilityPack.
/// </summary>
public static partial class HtmlParser {

    /// <summary>
    /// Parses HTML markup from a string using AngleSharp.
    /// </summary>
    /// <param name="html">HTML content to parse.</param>
    /// <returns>The parsed <see cref="IDocument"/>.</returns>
    /// <exception cref="InvalidDataException">
    /// The markup repeats <c>pre</c>, <c>listing</c> or empty end tags more than 25,000 times, which the parser cannot read safely.
    /// </exception>
    /// <example>
    /// <code>
    /// IDocument doc = HtmlParser.ParseWithAngleSharp("<p>Hello</p>");
    /// </code>
    /// </example>
    public static IDocument ParseWithAngleSharp(string html) {
        if (html == null) {
            throw new ArgumentNullException(nameof(html));
        }
        var parser = new global::AngleSharp.Html.Parser.HtmlParser();
        return HtmlDocumentLoader.Parse(parser, html);
    }

    /// <summary>
    /// Parses HTML markup using AngleSharp with cooperative cancellation.
    /// </summary>
    /// <param name="html">HTML content to parse.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The parsed document.</returns>
    public static async Task<IDocument> ParseWithAngleSharpAsync(
        string html,
        CancellationToken cancellationToken = default) {
        if (html == null) {
            throw new ArgumentNullException(nameof(html));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var parser = new global::AngleSharp.Html.Parser.HtmlParser();
        IDocument document = await Task.Run(() => HtmlDocumentLoader.Parse(parser, html), cancellationToken).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested) {
            document.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return document;
    }

    /// <summary>
    /// Downloads and parses HTML markup from a URL using AngleSharp.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <returns>The parsed <see cref="IDocument"/>.</returns>
    /// <example>
    /// <code>
    /// IDocument doc = await HtmlParser.ParseUrlWithAngleSharpAsync("https://example.com");
    /// </code>
    /// </example>
    /// <param name="client">Optional HTTP client used for downloading the page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<IDocument> ParseUrlWithAngleSharpAsync(string url, HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        if (url == null) {
            throw new ArgumentNullException(nameof(url));
        }
        HttpClient http = client ?? HtmlHttpClientFactory.Shared;
        string content = await HtmlUtilities.GetStringWithProperEncodingAsync(http, url, fetchOptions, cancellationToken).ConfigureAwait(false);
        return await ParseWithAngleSharpAsync(content, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Parses HTML markup from a string using HtmlAgilityPack.
    /// </summary>
    /// <param name="html">HTML content to parse.</param>
    /// <returns>The parsed <see cref="HtmlDocument"/>.</returns>
    public static HtmlDocument ParseWithHtmlAgilityPack(string html) {
        if (html == null) {
            throw new ArgumentNullException(nameof(html));
        }
        HtmlDocument doc = new();
        doc.LoadHtml(html);
        return doc;
    }

    /// <summary>
    /// Downloads and parses HTML markup from a URL using HtmlAgilityPack.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="client">Optional HTTP client used for downloading the page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <returns>The parsed <see cref="HtmlDocument"/>.</returns>
    public static async Task<HtmlDocument> ParseUrlWithHtmlAgilityPackAsync(string url, HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        if (url == null) {
            throw new ArgumentNullException(nameof(url));
        }
        HttpClient http = client ?? HtmlHttpClientFactory.Shared;
        string content = await HtmlUtilities.GetStringWithProperEncodingAsync(http, url, fetchOptions, cancellationToken).ConfigureAwait(false);
        return ParseWithHtmlAgilityPack(content);
    }

    /// <summary>
    /// Extracts table data from HTML markup using AngleSharp with detailed metadata.
    /// </summary>
    /// <param name="html">HTML content containing tables.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseTablesWithAngleSharpDetailed(
        string html,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        bool skipFooter = false,
        bool cleanHeaders = false,
        string? emptyValuePlaceholder = null,
        HtmlCellTextFormat cellTextFormat = HtmlCellTextFormat.Compact) {
        return ParseTablesWithAngleSharpDetailed(html, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls: false);
    }

    /// <summary>
    /// Extracts table data from HTML markup using AngleSharp with detailed metadata.
    /// </summary>
    /// <param name="html">HTML content containing tables.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <param name="includeLinkUrls">Whether to add companion URL columns for linked cells.</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseTablesWithAngleSharpDetailed(
        string html,
        IDictionary<string, string>? replaceContent,
        IDictionary<string, string>? replaceHeaders,
        bool allProperties,
        bool skipFooter,
        bool cleanHeaders,
        string? emptyValuePlaceholder,
        HtmlCellTextFormat cellTextFormat,
        bool includeLinkUrls) {
        return HtmlParserFromTable.ParseTablesWithAngleSharpDetailed(html, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls);
    }

    /// <summary>
    /// Extracts table data from an HTML file using AngleSharp with detailed metadata.
    /// </summary>
    /// <param name="filePath">Path to an HTML file.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseFileTablesWithAngleSharpDetailed(
        string filePath,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        bool skipFooter = false,
        bool cleanHeaders = false,
        string? emptyValuePlaceholder = null,
        HtmlCellTextFormat cellTextFormat = HtmlCellTextFormat.Compact) {
        return ParseFileTablesWithAngleSharpDetailed(filePath, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls: false);
    }

    /// <summary>
    /// Extracts table data from an HTML file using AngleSharp with detailed metadata.
    /// </summary>
    /// <param name="filePath">Path to the HTML file.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <param name="includeLinkUrls">Whether to add companion URL columns for linked cells.</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseFileTablesWithAngleSharpDetailed(
        string filePath,
        IDictionary<string, string>? replaceContent,
        IDictionary<string, string>? replaceHeaders,
        bool allProperties,
        bool skipFooter,
        bool cleanHeaders,
        string? emptyValuePlaceholder,
        HtmlCellTextFormat cellTextFormat,
        bool includeLinkUrls) {
        string html = HtmlUtilities.ReadFileChecked(filePath);
        return ParseTablesWithAngleSharpDetailed(html, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls);
    }

    /// <summary>
    /// Extracts table data from an HTML stream using AngleSharp with detailed metadata.
    /// </summary>
    /// <param name="stream">Readable stream containing HTML.</param>
    /// <param name="encoding">Optional text encoding. UTF-8 is used when omitted.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseStreamTablesWithAngleSharpDetailed(
        Stream stream,
        Encoding? encoding = null,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        bool skipFooter = false,
        bool cleanHeaders = false,
        string? emptyValuePlaceholder = null,
        HtmlCellTextFormat cellTextFormat = HtmlCellTextFormat.Compact) {
        return ParseStreamTablesWithAngleSharpDetailed(stream, encoding, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls: false);
    }

    /// <summary>
    /// Extracts table data from an HTML stream using AngleSharp with detailed metadata.
    /// </summary>
    /// <param name="stream">Stream containing HTML markup.</param>
    /// <param name="encoding">Optional text encoding. UTF-8 is used when not specified.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <param name="includeLinkUrls">Whether to add companion URL columns for linked cells.</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseStreamTablesWithAngleSharpDetailed(
        Stream stream,
        Encoding? encoding,
        IDictionary<string, string>? replaceContent,
        IDictionary<string, string>? replaceHeaders,
        bool allProperties,
        bool skipFooter,
        bool cleanHeaders,
        string? emptyValuePlaceholder,
        HtmlCellTextFormat cellTextFormat,
        bool includeLinkUrls) {
        string html = ReadHtmlStream(stream, encoding);
        return ParseTablesWithAngleSharpDetailed(html, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls);
    }

    /// <summary>
    /// Extracts table data from HTML markup using AngleSharp.
    /// </summary>
    /// <param name="html">HTML content containing tables.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <returns>List of tables with rows represented as dictionaries.</returns>
    public static List<List<Dictionary<string, string?>>> ParseTablesWithAngleSharp(
        string html,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false) {
        return HtmlParserFromTable.ParseTablesWithAngleSharp(html, replaceContent, replaceHeaders, allProperties);
    }

    /// <summary>
    /// Extracts table data from a web page using AngleSharp.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="client">Optional HTTP client used for downloading the page.</param>
    /// <param name="clientFactory">Factory used to create a temporary <see cref="HttpClient"/> when one is not supplied.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of tables with rows represented as dictionaries.</returns>
    public static async Task<List<List<Dictionary<string, string?>>>> ParseUrlTablesWithAngleSharpAsync(
        string url,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        HttpClient? client = null,
        Func<HttpClient>? clientFactory = null,
        HtmlHttpFetchOptions? fetchOptions = null,
        CancellationToken cancellationToken = default) {
        return await HtmlParserFromTable.ParseUrlTablesWithAngleSharpAsync(url, replaceContent, replaceHeaders, allProperties, client, clientFactory, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts table data from HTML markup using HtmlAgilityPack with detailed metadata.
    /// </summary>
    /// <param name="html">HTML content containing tables.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseTablesWithHtmlAgilityPackDetailed(
        string html,
        bool reverseTable = false,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        bool skipFooter = false,
        bool cleanHeaders = false,
        string? emptyValuePlaceholder = null,
        HtmlCellTextFormat cellTextFormat = HtmlCellTextFormat.Compact) {
        return ParseTablesWithHtmlAgilityPackDetailed(html, reverseTable, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls: false);
    }

    /// <summary>
    /// Extracts table data from HTML markup using HtmlAgilityPack with detailed metadata.
    /// </summary>
    /// <param name="html">HTML content containing tables.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <param name="includeLinkUrls">Whether to add companion URL columns for linked cells.</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseTablesWithHtmlAgilityPackDetailed(
        string html,
        bool reverseTable,
        IDictionary<string, string>? replaceContent,
        IDictionary<string, string>? replaceHeaders,
        bool allProperties,
        bool skipFooter,
        bool cleanHeaders,
        string? emptyValuePlaceholder,
        HtmlCellTextFormat cellTextFormat,
        bool includeLinkUrls) {
        return HtmlParserFromTable.ParseTablesWithHtmlAgilityPackDetailed(html, reverseTable, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls);
    }

    /// <summary>
    /// Extracts table data from an HTML file using HtmlAgilityPack with detailed metadata.
    /// </summary>
    /// <param name="filePath">Path to an HTML file.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseFileTablesWithHtmlAgilityPackDetailed(
        string filePath,
        bool reverseTable = false,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        bool skipFooter = false,
        bool cleanHeaders = false,
        string? emptyValuePlaceholder = null,
        HtmlCellTextFormat cellTextFormat = HtmlCellTextFormat.Compact) {
        return ParseFileTablesWithHtmlAgilityPackDetailed(filePath, reverseTable, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls: false);
    }

    /// <summary>
    /// Extracts table data from an HTML file using HtmlAgilityPack with detailed metadata.
    /// </summary>
    /// <param name="filePath">Path to the HTML file.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <param name="includeLinkUrls">Whether to add companion URL columns for linked cells.</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseFileTablesWithHtmlAgilityPackDetailed(
        string filePath,
        bool reverseTable,
        IDictionary<string, string>? replaceContent,
        IDictionary<string, string>? replaceHeaders,
        bool allProperties,
        bool skipFooter,
        bool cleanHeaders,
        string? emptyValuePlaceholder,
        HtmlCellTextFormat cellTextFormat,
        bool includeLinkUrls) {
        string html = HtmlUtilities.ReadFileChecked(filePath);
        return ParseTablesWithHtmlAgilityPackDetailed(html, reverseTable, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls);
    }

    /// <summary>
    /// Extracts table data from an HTML stream using HtmlAgilityPack with detailed metadata.
    /// </summary>
    /// <param name="stream">Readable stream containing HTML.</param>
    /// <param name="encoding">Optional text encoding. UTF-8 is used when omitted.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseStreamTablesWithHtmlAgilityPackDetailed(
        Stream stream,
        Encoding? encoding = null,
        bool reverseTable = false,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        bool skipFooter = false,
        bool cleanHeaders = false,
        string? emptyValuePlaceholder = null,
        HtmlCellTextFormat cellTextFormat = HtmlCellTextFormat.Compact) {
        return ParseStreamTablesWithHtmlAgilityPackDetailed(stream, encoding, reverseTable, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls: false);
    }

    /// <summary>
    /// Extracts table data from an HTML stream using HtmlAgilityPack with detailed metadata.
    /// </summary>
    /// <param name="stream">Stream containing HTML markup.</param>
    /// <param name="encoding">Optional text encoding. UTF-8 is used when not specified.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="skipFooter">Whether to skip HTML table footer elements.</param>
    /// <param name="cleanHeaders">Whether to automatically clean special characters from header names.</param>
    /// <param name="emptyValuePlaceholder">Value to use for empty cells.</param>
    /// <param name="cellTextFormat">Controls how cell text is flattened (compact, lines, markdown).</param>
    /// <param name="includeLinkUrls">Whether to add companion URL columns for linked cells.</param>
    /// <returns>List of table parse results with metadata.</returns>
    public static List<HtmlTableResult> ParseStreamTablesWithHtmlAgilityPackDetailed(
        Stream stream,
        Encoding? encoding,
        bool reverseTable,
        IDictionary<string, string>? replaceContent,
        IDictionary<string, string>? replaceHeaders,
        bool allProperties,
        bool skipFooter,
        bool cleanHeaders,
        string? emptyValuePlaceholder,
        HtmlCellTextFormat cellTextFormat,
        bool includeLinkUrls) {
        string html = ReadHtmlStream(stream, encoding);
        return ParseTablesWithHtmlAgilityPackDetailed(html, reverseTable, replaceContent, replaceHeaders, allProperties, skipFooter, cleanHeaders, emptyValuePlaceholder, cellTextFormat, includeLinkUrls);
    }

    /// <summary>
    /// Extracts table data from HTML markup using HtmlAgilityPack.
    /// </summary>
    /// <param name="html">HTML content containing tables.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <returns>List of tables with rows represented as dictionaries.</returns>
    public static List<List<Dictionary<string, string?>>> ParseTablesWithHtmlAgilityPack(
        string html,
        bool reverseTable = false,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false) {
        return HtmlParserFromTable.ParseTablesWithHtmlAgilityPack(html, reverseTable, replaceContent, replaceHeaders, allProperties);
    }

    /// <summary>
    /// Extracts table data from a web page using HtmlAgilityPack.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="reverseTable">Whether to treat rows as key/value pairs.</param>
    /// <param name="replaceContent">Dictionary of text replacements for table cells.</param>
    /// <param name="replaceHeaders">Dictionary of text replacements for header cells.</param>
    /// <param name="allProperties">Whether to pad rows with missing cells.</param>
    /// <param name="client">Optional HTTP client used for downloading the page.</param>
    /// <param name="clientFactory">Factory used to create a temporary <see cref="HttpClient"/> when one is not supplied.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of tables with rows represented as dictionaries.</returns>
    public static async Task<List<List<Dictionary<string, string?>>>> ParseUrlTablesWithHtmlAgilityPackAsync(
        string url,
        bool reverseTable = false,
        IDictionary<string, string>? replaceContent = null,
        IDictionary<string, string>? replaceHeaders = null,
        bool allProperties = false,
        HttpClient? client = null,
        Func<HttpClient>? clientFactory = null,
        HtmlHttpFetchOptions? fetchOptions = null,
        CancellationToken cancellationToken = default) {
        return await HtmlParserFromTable.ParseUrlTablesWithHtmlAgilityPackAsync(url, reverseTable, replaceContent, replaceHeaders, allProperties, client, clientFactory, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts list items from HTML markup using AngleSharp.
    /// </summary>
    /// <param name="html">HTML content containing lists.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <returns>List of lists with item texts.</returns>
    public static List<List<string>> ParseListsWithAngleSharp(string html, string tagPlaceholder = " ") {
        return HtmlParserFromList.ParseListsWithAngleSharp(html, tagPlaceholder);
    }

    /// <summary>
    /// Extracts list items from a web page using AngleSharp.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of lists with item texts.</returns>
    /// <param name="client">Optional HTTP client.</param>
    public static async Task<List<List<string>>> ParseUrlListsWithAngleSharpAsync(string url, string tagPlaceholder = " ", HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        return await HtmlParserFromList.ParseUrlListsWithAngleSharpAsync(url, tagPlaceholder, client, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts list items from HTML markup using HtmlAgilityPack.
    /// </summary>
    /// <param name="html">HTML content containing lists.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <returns>List of lists with item texts.</returns>
    public static List<List<string>> ParseListsWithHtmlAgilityPack(string html, string tagPlaceholder = " ") {
        return HtmlParserFromList.ParseListsWithHtmlAgilityPack(html, tagPlaceholder);
    }

    /// <summary>
    /// Extracts list items from a web page using HtmlAgilityPack.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of lists with item texts.</returns>
    /// <param name="client">Optional HTTP client.</param>
    public static async Task<List<List<string>>> ParseUrlListsWithHtmlAgilityPackAsync(string url, string tagPlaceholder = " ", HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        return await HtmlParserFromList.ParseUrlListsWithHtmlAgilityPackAsync(url, tagPlaceholder, client, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts list items from HTML markup using AngleSharp with metadata.
    /// </summary>
    /// <param name="html">HTML content containing lists.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <returns>List parse results with metadata.</returns>
    public static List<HtmlListResult> ParseListsWithAngleSharpDetailed(string html, string tagPlaceholder = " ") {
        return HtmlParserFromList.ParseListsWithAngleSharpDetailed(html, tagPlaceholder);
    }

    /// <summary>
    /// Extracts list items from a web page using AngleSharp with metadata.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List parse results with metadata.</returns>
    /// <param name="client">Optional HTTP client.</param>
    public static async Task<List<HtmlListResult>> ParseUrlListsWithAngleSharpDetailedAsync(string url, string tagPlaceholder = " ", HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        return await HtmlParserFromList.ParseUrlListsWithAngleSharpDetailedAsync(url, tagPlaceholder, client, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts list items from HTML markup using HtmlAgilityPack with metadata.
    /// </summary>
    /// <param name="html">HTML content containing lists.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <returns>List parse results with metadata.</returns>
    public static List<HtmlListResult> ParseListsWithHtmlAgilityPackDetailed(string html, string tagPlaceholder = " ") {
        return HtmlParserFromList.ParseListsWithHtmlAgilityPackDetailed(html, tagPlaceholder);
    }

    /// <summary>
    /// Extracts list items from a web page using HtmlAgilityPack with metadata.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="tagPlaceholder">Placeholder inserted between text segments.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List parse results with metadata.</returns>
    /// <param name="client">Optional HTTP client.</param>
    public static async Task<List<HtmlListResult>> ParseUrlListsWithHtmlAgilityPackDetailedAsync(string url, string tagPlaceholder = " ", HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        return await HtmlParserFromList.ParseUrlListsWithHtmlAgilityPackDetailedAsync(url, tagPlaceholder, client, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts form definitions from HTML markup using AngleSharp.
    /// </summary>
    /// <param name="html">HTML content containing forms.</param>
    /// <returns>List of form parse results.</returns>
    public static List<HtmlFormResult> ParseFormsWithAngleSharp(string html) {
        return HtmlParserFromForm.ParseFormsWithAngleSharp(html);
    }

    /// <summary>Extracts forms and resolves their actions against an absolute document address.</summary>
    /// <param name="html">HTML content containing forms.</param>
    /// <param name="sourceUri">Document address, or null when it is unknown.</param>
    /// <returns>Forms with field inventory, successful values, and address metadata.</returns>
    public static List<HtmlFormResult> ParseFormsWithAngleSharp(string html, Uri? sourceUri) =>
        HtmlParserFromForm.ParseFormsWithAngleSharp(html, sourceUri);

    /// <summary>
    /// Extracts form definitions from a web page using AngleSharp.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="client">Optional HTTP client.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of form parse results.</returns>
    public static async Task<List<HtmlFormResult>> ParseUrlFormsWithAngleSharpAsync(string url, HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        return await HtmlParserFromForm.ParseUrlFormsWithAngleSharpAsync(url, client, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts <c>&lt;meta&gt;</c> tag information from HTML markup.
    /// </summary>
    /// <param name="html">HTML content containing meta tags.</param>
    /// <returns>List of meta tag name/content pairs.</returns>
    public static List<HtmlMetaTag> ParseMetaTags(string html) {
        return HtmlParserFromMeta.ParseMetaTags(html);
    }

    /// <summary>
    /// Extracts <c>&lt;meta&gt;</c> tag information from a web page.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="client">Optional HTTP client.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of meta tag name/content pairs.</returns>
    public static async Task<List<HtmlMetaTag>> ParseUrlMetaTagsAsync(string url, HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        return await HtmlParserFromMeta.ParseUrlMetaTagsAsync(url, client, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Extracts Open Graph metadata from HTML markup.
    /// </summary>
    /// <param name="html">HTML content containing Open Graph meta tags.</param>
    /// <returns>Parsed Open Graph metadata.</returns>
    public static HtmlOpenGraph ParseOpenGraph(string html) {
        return HtmlParserFromOpenGraph.ParseOpenGraph(html);
    }

    /// <summary>
    /// Extracts Open Graph metadata from a web page.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="client">Optional HTTP client.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Parsed Open Graph metadata.</returns>
    public static async Task<HtmlOpenGraph> ParseUrlOpenGraphAsync(string url, HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
        return await HtmlParserFromOpenGraph.ParseUrlOpenGraphAsync(url, client, fetchOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Converts HTML markup to Markdown.
    /// </summary>
    /// <param name="html">HTML content to convert.</param>
    /// <param name="pageUrl">Optional absolute page URL used to resolve relative links and images.</param>
    /// <returns>Markdown converted from the provided HTML.</returns>
    public static string ConvertToMarkdown(string html, string? pageUrl = null) {
        return HtmlParserToMarkdown.ConvertToMarkdown(html, pageUrl);
    }

    /// <summary>
    /// Extracts microdata items from HTML markup.
    /// </summary>
    /// <param name="html">HTML content containing microdata.</param>
    /// <returns>List of microdata items.</returns>
      public static List<HtmlMicrodataItem> ParseMicrodataItems(string html) {
          return HtmlParserFromMicrodata.ParseMicrodataItems(html);
      }

    /// <summary>
    /// Extracts microdata items from a web page.
    /// </summary>
    /// <param name="url">URL of the page to download.</param>
    /// <param name="client">Optional HTTP client.</param>
    /// <param name="fetchOptions">Optional response-size policy.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of microdata items.</returns>
      public static async Task<List<HtmlMicrodataItem>> ParseUrlMicrodataItemsAsync(string url, HttpClient? client = null, HtmlHttpFetchOptions? fetchOptions = null, CancellationToken cancellationToken = default) {
          return await HtmlParserFromMicrodata.ParseUrlMicrodataItemsAsync(url, client, fetchOptions, cancellationToken).ConfigureAwait(false);
      }

      /// <summary>
      /// Extracts JSON-LD objects from HTML markup and deserializes them to the specified model.
      /// </summary>
      /// <typeparam name="T">Type to deserialize JSON-LD blocks into.</typeparam>
      /// <param name="html">HTML content containing JSON-LD script blocks.</param>
      /// <returns>List of deserialized models.</returns>
      public static List<T> ParseJsonLd<T>(string html) {
          if (html == null) {
              throw new ArgumentNullException(nameof(html));
          }
          IDocument document = ParseWithAngleSharp(html);
          return MicrodataParser.ExtractJsonLd<T>(document);
      }

    /// <summary>
    /// Compares microdata items with built-in schema definitions and returns mismatches.
    /// </summary>
    /// <param name="items">Microdata items to validate.</param>
    /// <returns>List of mismatches found.</returns>
      public static List<MicrodataSchemaMismatch> ValidateMicrodataItems(List<HtmlMicrodataItem> items) {
          return MicrodataSchemaValidator.Validate(items);
      }


    /// <summary>
    /// Clean the header name to remove problematic characters that can cause PowerShell formatting issues.
    /// This method is useful for both PowerShell and C# consumers to ensure header names are safe for property access.
    /// </summary>
    /// <param name="headerName">The header name to clean.</param>
    /// <returns>The cleaned header name.</returns>
    public static string CleanHeaderName(string headerName) {
        if (string.IsNullOrEmpty(headerName)) {
            return headerName;
        }

        // Remove or replace problematic characters that can cause PowerShell formatting issues
        return headerName
            .Replace("*", "")           // Remove asterisks
            .Replace("‡", "")           // Remove double dagger symbols
            .Replace("†", "")           // Remove dagger symbols
            .Replace("#", "")           // Remove hash symbols
            .Replace("$", "")           // Remove dollar signs
            .Replace("@", "")           // Remove at symbols
            .Replace("!", "")           // Remove exclamation marks
            .Replace("?", "")           // Remove question marks
            .Replace("%", "")           // Remove percent symbols
            .Replace("&", "and")        // Replace ampersand with "and"
            .Replace("(", "")           // Remove opening parenthesis
            .Replace(")", "")           // Remove closing parenthesis
            .Replace("[", "")           // Remove opening bracket
            .Replace("]", "")           // Remove closing bracket
            .Replace("{", "")           // Remove opening brace
            .Replace("}", "")           // Remove closing brace
            .Replace("|", "")           // Remove pipe symbols
            .Replace("\\", "")          // Remove backslashes
            .Replace("/", "")           // Remove forward slashes
            .Replace(":", "")           // Remove colons
            .Replace(";", "")           // Remove semicolons
            .Replace("\"", "")          // Remove quotes
            .Replace("'", "")           // Remove apostrophes
            .Replace("`", "")           // Remove backticks
            .Replace("~", "")           // Remove tildes
            .Replace("^", "")           // Remove carets
            .Replace("<", "")           // Remove less than
            .Replace(">", "")           // Remove greater than
            .Replace("=", "")           // Remove equals
            .Replace("+", "")           // Remove plus
            .Replace("-", "")           // Remove hyphens
            .Trim();                    // Remove leading/trailing whitespace
    }

    /// <summary>
    /// Ensure all names are unique by appending an index when duplicates are detected.
    /// </summary>
    /// <param name="names">Collection of names to sanitize.</param>
    public static void EnsureUniqueNames(IList<string> names) {
        if (names == null) {
            throw new ArgumentNullException(nameof(names));
        }

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < names.Count; i++) {
            reserved.Add(string.IsNullOrEmpty(names[i]) ? i.ToString(System.Globalization.CultureInfo.InvariantCulture) : names[i]);
        }
        var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < names.Count; i++) {
            if (string.IsNullOrEmpty(names[i])) {
                emitted.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        Dictionary<string, int> counters = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < names.Count; i++) {
            string name = names[i];
            if (string.IsNullOrEmpty(name)) {
                continue;
            }
            if (emitted.Add(name)) {
                names[i] = name;
                continue;
            }
            counters.TryGetValue(name, out int count);
            string unique;
            do {
                count++;
                unique = name + count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            } while (!reserved.Add(unique));
            counters[name] = count;
            emitted.Add(unique);
            LoggingMessages.Logger.WriteWarning($"Duplicate header '{name}' detected. Renaming to '{unique}'.");
            names[i] = unique;
        }
    }

    private static string ReadHtmlStream(Stream stream, Encoding? encoding) {
        if (stream == null) {
            throw new ArgumentNullException(nameof(stream));
        }

        if (!stream.CanRead) {
            throw new ArgumentException("Stream must be readable.", nameof(stream));
        }

        using var reader = new StreamReader(stream, encoding ?? Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
        return reader.ReadToEnd();
    }
}
