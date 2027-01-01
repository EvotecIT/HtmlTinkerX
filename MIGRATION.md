# Migrating to HtmlTinkerX 4.0

HtmlTinkerX now uses OfficeIMO 4. Projects that also reference OfficeIMO packages need to move them to 4.0.1 or later at the same time; OfficeIMO 3 and 4 can't be loaded together.

- `HtmlPageReaderOptions.ConversionOptions` is an `OfficeIMO.Html.HtmlLoadOptions`. The type was called `HtmlConversionDocumentOptions` in OfficeIMO 3.
- `HtmlParserToMarkdown.ConvertToMarkdownDocument` and `HtmlPageDocument.Content` return OfficeIMO 4 types. For example, image blocks have `AltText` and `Hyperlink` instead of `Alt` and `LinkUrl`. The [OfficeIMO 4.0 upgrade guide](https://github.com/EvotecIT/OfficeIMO/blob/master/Docs/Migration/4.0/README.md) lists every change.
- PowerShell commands and their parameters are unchanged.

## Changes in 4.0.2

- Screenshots use ChartForgeX 5.8. HtmlTinkerX 4.0.1 and earlier can't take screenshots in a project that also uses ChartForgeX 5.8, so update both together.

## Changes in 4.0.1

- Suggested fields from `Find-HtmlSelector` return repeated siblings, such as tags, as one list. Names such as `Link2` and `Link3` become a single `Link` field with `All = $true` when the number of siblings clearly varies. Table cells, and siblings where only the last one is sometimes missing, stay separate fields.
- `Select-HtmlData -Property` and `Export-HtmlExtractionRecipe -Property` stop on a setting they do not know. `Type = [decimal]` used to be ignored and returned text; use `DataType`.
- Regenerate suggested commands that you saved earlier if they contain text from a page. Typographic quotes in that text are now escaped, so they can no longer end a string.
- `HtmlParserToText.ConvertToText` and `Convert-HtmlToText` put a space where a `<br>` separates two words. `a<br>b` used to become `ab`.
- Pages labelled `ISO-8859-1` or `US-ASCII` are read as Windows-1252, as browsers do, so typographic quotes and the euro sign are readable.
- `ParseSyndicationItems` leaves `Url` empty when an RSS item has no link and its `guid` has `isPermaLink="false"`. Use `Id` to identify such an item.
- `FormatHtml` and `OptimizeHtml` return markup with more than 256 nested elements unchanged and log a warning. Such markup used to end the process.
- `FormatHtml`, `OptimizeHtml`, `OptimizeJavaScript` and `OptimizeCss` leave scripts and styles that nest too deeply unchanged and log a warning. Such code used to end the process.
- `OptimizeJavaScript` and `Optimize-JavaScript` return a script with a syntax error unchanged, like `OptimizeCss` does. Part of the script used to be dropped.
- Parsing a page with more than 25,000 `<pre>`, `<listing>` or empty end tags throws an `InvalidDataException`.
- `ParseLinks` and `ConvertFrom-HtmlLink` resolve relative links against the page's own `<base href>`, as browsers do. Without a page URL, `/path` stays as it is on Linux and macOS instead of becoming `file:///path`.

# Migrating to HtmlTinkerX 3.0

HtmlTinkerX 3.0 replaces the browser PDF parameter-list APIs with request and options objects. The PowerShell `Save-HtmlBrowserPdf` command keeps its existing parameters.

## OfficeIMO HTML and Markdown types

Update explicit C# type references to the OfficeIMO names:

| Previous type | Current type |
| --- | --- |
| `MarkdownDoc` | `MarkdownDocument` |
| `HtmlListingCardMetadataMode` | `MarkdownHtmlListingCardMetadataMode` |

`HtmlParserToMarkdown.ConvertToMarkdownDocument` returns an owned `MarkdownDocument`. Dispose it when finished:

```csharp
using OfficeIMO.Markdown;
using HtmlTinkerX;

using MarkdownDocument document = HtmlParserToMarkdown.ConvertToMarkdownDocument("<h1>Title</h1>");
string markdown = document.ToMarkdown();
```

The PowerShell `ListingCardMetadataMode` parameter keeps the `Preserve` and `SuppressInRepeatedCards` values.

## URL, HTML string, and file capture

Use `HtmlBrowserPdfRenderer` for capture that owns the browser lifecycle. It reuses bounded Chromium processes and creates an isolated browser context for each request.

```csharp
await using var renderer = new HtmlBrowserPdfRenderer(
    new HtmlBrowserPdfRendererOptions(maximumBrowserInstances: 2));

var request = new HtmlBrowserPdfRequest(
    HtmlBrowserPdfSource.FromUrl("https://example.com"),
    pdfOptions: new HtmlBrowserPdfOptions(
        format: PdfPageFormat.A4,
        printBackground: true),
    navigationTimeout: 30_000);

HtmlBrowserPdfResult result = await renderer.CaptureAsync(request);
await File.WriteAllBytesAsync("page.pdf", result.PdfBytes);
```

`HtmlBrowserPdfSource.FromHtml(markup, baseUri)` and `HtmlBrowserPdfSource.FromFile(path)` use the same request contract. A direct local `file:` base now gives HTML-string capture a file origin so relative local assets load within that base directory.

Initial navigation uses `HtmlBrowserPdfRequest.NavigationTimeout`. `HtmlBrowserPdfReadiness.Timeout` now applies only to each configured load-state, selector, function, or stability check, so a short readiness deadline no longer shortens source loading.

`HtmlBrowserPdfRequest.PreparationTimeout` is a required finite deadline for post-navigation browser preparation, including media emulation, and defaults to 30 seconds. A preparation timeout invalidates and recycles the affected browser slot.

`HtmlBrowserPdfRequest.BeforeCaptureScriptTimeout` bounds an optional pre-capture script independently and defaults to 30 seconds. Set it to zero only when the script may intentionally run without a deadline.

`HtmlBrowserPdfRequest.PdfTimeout` independently bounds Chromium PDF generation and also defaults to 30 seconds. A PDF timeout aborts and recycles the affected browser without replaying the capture.

`HtmlBrowserPdfRequest.MaximumPdfBytes` defaults to 128 MiB. The pooled renderer uses Chromium's streaming PDF transport and stops reading once the configured limit is reached. Set the value to zero only when a trusted workload intentionally needs the legacy unbounded `PdfAsync` behavior.

Per-render headers and local/session storage are limited to the source origin. HTML-string capture must provide an absolute HTTP or HTTPS `baseUri` when using those values; HtmlTinkerX navigates the supplied markup at that origin while still resolving relative resources from the base URI. This prevents credentials from being broadcast to cross-origin frames and resources. Capture now fails when Chromium rejects a requested storage entry because of origin policy or quota, rather than continuing with partially initialized application state.

Per-render headers apply to same-origin HTTP(S) page and popup, subresource, and dedicated-worker requests. Browser WebSocket handshakes do not support arbitrary request headers; use scoped cookies or page authentication state when a WS/WSS endpoint requires credentials.

Browser file inputs now require local paths. UNC/device paths are rejected on every platform. Windows mapped or substituted drives and symbolic-link, junction, or reparse-point indirection are rejected before file content is probed. User-controlled Unix symbolic-link components are rejected too. Public-network and host-filtered renderer policies also disable non-proxied WebRTC UDP and QUIC; opt into private-network access only when the page is trusted to use those transports.

## Already-loaded pages

The long `GetPagePdfAsync` and `SavePagePdfAsync` overloads were removed. Pass immutable print and readiness objects instead:

```csharp
await HtmlBrowser.SavePagePdfAsync(
    session.Page,
    "page.pdf",
    new HtmlBrowserPdfOptions(
        landscape: true,
        format: PdfPageFormat.A4,
        marginTop: "12mm",
        marginBottom: "12mm"),
    new HtmlBrowserPdfReadiness(
        skipLoadState: true,
        selector: "[data-report-ready]"),
    cancellationToken);
```

Omit readiness when the caller has already prepared the page. Cancelling an active direct-page PDF operation closes that caller-owned page because Playwright does not expose cancellation for Chromium printing.

`HtmlBrowserPdfOptions` defaults to A4 with background graphics enabled. To reproduce the old direct-page defaults, set `format: null` and `printBackground: false` explicitly.

## HTTPS certificates

Browser sessions and browser tests now validate HTTPS certificates by default. Set `HtmlBrowserLaunchOptions.IgnoreHTTPSErrors = true`, `HtmlBrowserPdfRendererOptions(ignoreHttpsErrors: true)`, or the PowerShell `-IgnoreHttpsErrors` switch only for a source whose certificate you intentionally trust. The pooled renderer applies this opt-in to its dedicated Chromium processes and isolated contexts.

Browser PDF output remains Chromium-only. Firefox and WebKit cannot service a PDF request.
