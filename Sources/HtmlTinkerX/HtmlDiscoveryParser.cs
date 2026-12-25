using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Dom;
using AngleSharpHtmlParser = AngleSharp.Html.Parser.HtmlParser;

namespace HtmlTinkerX;

/// <summary>
/// Parses common web discovery formats such as sitemaps, RSS and Atom feeds.
/// </summary>
public static class HtmlDiscoveryParser {
    /// <summary>
    /// Extracts anchor links from HTML together with link text and nearby parent context.
    /// Relative links resolve like in a browser, including against the page's own base element.
    /// </summary>
    public static IReadOnlyList<HtmlDiscoveredLink> ParseLinks(string html, Uri? baseUri = null, int maxContextLength = 300) {
        if (html == null) {
            throw new ArgumentNullException(nameof(html));
        }

        AngleSharpHtmlParser parser = new();
        using AngleSharp.Html.Dom.IHtmlDocument document = HtmlDocumentLoader.Parse(parser, html);
        return ParseLinksDocument(document, baseUri, maxContextLength);
    }

    internal static IReadOnlyList<HtmlDiscoveredLink> ParseLinksDocument(IDocument document, Uri? baseUri = null, int maxContextLength = 300) {
        Uri? effectiveBaseUri = HtmlUriUtility.GetBaseUri(document, baseUri);
        Uri? pageUri = baseUri ?? effectiveBaseUri;
        IElement? contextSource = null;
        string contextText = string.Empty;
        return document.QuerySelectorAll("a[href]")
            .Select(anchor => {
                string href = anchor.GetAttribute("href") ?? string.Empty;
                string resolved = HtmlUriUtility.ResolveUrl(href, effectiveBaseUri);
                string text = HtmlTextUtility.NormalizeWhitespace(anchor.TextContent);
                string title = HtmlTextUtility.NormalizeWhitespace(anchor.GetAttribute("title") ?? string.Empty);
                // Links next to each other share their context, so a long list of them is read once.
                IElement source = anchor.ParentElement ?? anchor;
                if (!ReferenceEquals(source, contextSource)) {
                    contextSource = source;
                    contextText = ReadContext(source, maxContextLength);
                }

                string context = contextText.Length > 0 ? contextText : Truncate(text, maxContextLength);

                bool isExternal = pageUri != null
                    && Uri.TryCreate(resolved, UriKind.Absolute, out Uri? resolvedUri)
                    && !HtmlUriUtility.HasSameOrigin(pageUri, resolvedUri);

                return new HtmlDiscoveredLink {
                    Url = resolved,
                    Href = href.Trim(),
                    Text = text,
                    Title = title,
                    Context = context,
                    IsExternal = isExternal
                };
            })
            .Where(static link => !string.IsNullOrWhiteSpace(link.Url))
            .ToArray();
    }

    /// <summary>
    /// Extracts URLs from a sitemap urlset or sitemap index document.
    /// </summary>
    /// <remarks>Common mistakes are repaired and a document with a DOCTYPE is rejected; see <see cref="ParseSitemapEntries"/>.</remarks>
    /// <exception cref="ArgumentNullException">The XML is null.</exception>
    /// <exception cref="System.Xml.XmlException">The XML is cut off, malformed beyond the repairs above, or contains a DOCTYPE.</exception>
    public static IReadOnlyList<string> ParseSitemapUrls(string xml, Uri? baseUri = null) {
        return ParseSitemapEntries(xml, baseUri)
            .Select(static entry => entry.Url)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Reads page and child-sitemap locations with their optional modification dates.
    /// Entries retain document order; callers can prioritize recent entries before applying a crawl limit.
    /// Extension locations such as image URLs are excluded. Missing or invalid dates remain null.
    /// </summary>
    /// <remarks>
    /// Sitemaps never need a document type declaration, so a document with a DOCTYPE is rejected like malformed XML.
    /// Lone ampersands, HTML entities, invalid characters, undeclared prefixes, blank lines before the document and text after it are repaired.
    /// A plain text sitemap with one URL per line is read as well.
    /// A well-formed document whose root is not <c>urlset</c> or <c>sitemapindex</c> returns no entries.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The XML is null.</exception>
    /// <exception cref="System.Xml.XmlException">The XML is cut off, malformed beyond the repairs above, or contains a DOCTYPE.</exception>
    public static IReadOnlyList<HtmlSitemapEntry> ParseSitemapEntries(string xml, Uri? baseUri = null) {
        if (xml == null) {
            throw new ArgumentNullException(nameof(xml));
        }

        string text = xml.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
            return text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(static line => line.Trim())
                .Where(static line => Uri.TryCreate(line, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                .Select(line => new HtmlSitemapEntry { Url = HtmlUriUtility.ResolveUrl(line, baseUri) })
                .ToArray();
        }

        XDocument document = HtmlXmlRepair.Load(xml, DtdProcessing.Prohibit);
        XElement? root = document.Root;
        if (root == null || (root.Name.LocalName != "urlset" && root.Name.LocalName != "sitemapindex")) {
            return Array.Empty<HtmlSitemapEntry>();
        }
        bool isIndex = root.Name.LocalName == "sitemapindex";
        XNamespace ns = root.Name.Namespace;
        return root.Elements(ns + (isIndex ? "sitemap" : "url"))
            .Select(element => new HtmlSitemapEntry {
                Url = HtmlUriUtility.ResolveUrl(element.Element(ns + "loc")?.Value ?? string.Empty, baseUri),
                LastModified = TryParseDate(element.Element(ns + "lastmod")?.Value ?? string.Empty),
                IsSitemap = isIndex
            })
            .Where(static entry => !string.IsNullOrWhiteSpace(entry.Url))
            .ToArray();
    }

    /// <summary>
    /// Extracts normalized items from an RSS or Atom feed document.
    /// </summary>
    /// <remarks>A DOCTYPE is skipped; see <see cref="ParseSyndicationFeed"/>.</remarks>
    public static IReadOnlyList<HtmlSyndicationItem> ParseSyndicationItems(string xml, Uri? baseUri = null, string? sourceFeedUrl = null) =>
        ParseSyndicationFeed(xml, baseUri, sourceFeedUrl).Items;

    /// <summary>
    /// Extracts an RSS or Atom feed document: its channel-level title, link and last-updated time, and its normalized items.
    /// </summary>
    /// <remarks>
    /// A DOCTYPE is skipped rather than rejected, because RSS 0.91 feeds commonly declare one. Its entity
    /// declarations are not read, so a feed that uses an entity defined only in its DTD is rejected as malformed XML.
    /// Lone ampersands, HTML entities, invalid characters, undeclared prefixes, unescaped HTML in text elements, blank
    /// lines before the document and text after it are repaired. A feed that is cut off is rejected, so missing items are never taken for removed ones.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The XML is null.</exception>
    /// <exception cref="System.Xml.XmlException">The XML is cut off, malformed beyond the repairs above, or uses an entity it does not define.</exception>
    public static HtmlSyndicationFeed ParseSyndicationFeed(string xml, Uri? baseUri = null, string? sourceFeedUrl = null) {
        if (xml == null) {
            throw new ArgumentNullException(nameof(xml));
        }

        XDocument document = HtmlXmlRepair.Load(xml, DtdProcessing.Ignore);
        XElement? root = document.Root;
        if (root == null) {
            return new HtmlSyndicationFeed { SourceFeedUrl = sourceFeedUrl };
        }

        if (string.Equals(root.Name.LocalName, "feed", StringComparison.OrdinalIgnoreCase)) {
            return new HtmlSyndicationFeed {
                Title = ElementValue(root, "title"),
                Url = GetAtomLink(root, baseUri),
                // Atom 0.3 feeds use modified.
                Updated = TryParseDate(HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(root, "updated"), ElementValue(root, "modified"))),
                SourceFeedUrl = sourceFeedUrl,
                Items = ParseAtomItems(root, baseUri, sourceFeedUrl)
            };
        }

        XElement? channel = document.Descendants().FirstOrDefault(static element => string.Equals(element.Name.LocalName, "channel", StringComparison.OrdinalIgnoreCase));
        return new HtmlSyndicationFeed {
            Title = channel == null ? string.Empty : ElementValue(channel, channel.Name.Namespace, "title"),
            // The channel's own link, not an atom:link rel="self" that many RSS 2.0 feeds also carry.
            Url = channel == null ? string.Empty : HtmlUriUtility.ResolveUrl(ElementValue(channel, channel.Name.Namespace, "link"), baseUri),
            Updated = channel == null ? null : TryParseDate(HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(channel, "lastBuildDate"), ElementValue(channel, "pubDate"),
                ElementValue(channel, DublinCore, "date"))),
            SourceFeedUrl = sourceFeedUrl,
            Items = ParseRssItems(document, baseUri, sourceFeedUrl)
        };
    }

    private static IReadOnlyList<HtmlSyndicationItem> ParseRssItems(XDocument document, Uri? baseUri, string? sourceFeedUrl) {
        List<HtmlSyndicationItem> items = new();
        foreach (XElement item in document.Descendants().Where(static element => string.Equals(element.Name.LocalName, "item", StringComparison.OrdinalIgnoreCase))) {
            string title = ElementValue(item, "title");
            string link = HtmlUriUtility.ResolveUrl(ElementValue(item, "link"), baseUri);
            XElement? guid = FirstChild(item, "guid");
            string? id = EmptyToNull(guid?.Value);
            // RSS 2.0: a guid is a permalink unless isPermaLink="false".
            bool idIsPermaLink = id != null && !string.Equals(guid!.Attribute("isPermaLink")?.Value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(link) && idIsPermaLink) {
                link = HtmlUriUtility.ResolveUrl(id!, baseUri);
            }

            items.Add(new HtmlSyndicationItem {
                Title = title,
                Url = link,
                Summary = HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(item, "description"), ElementValue(item, "summary")),
                // Many feeds (WordPress, RSS 1.0/RDF, Jamf) date items only with Dublin Core: dc:date, dcterms:created, dcterms:modified.
                Published = TryParseDate(HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(item, "pubDate"), ElementValue(item, "published"),
                    ElementValue(item, DublinCore, "date"), ElementValue(item, DublinCoreTerms, "created"), ElementValue(item, DublinCoreTerms, "date"))),
                Updated = TryParseDate(HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(item, "updated"), ElementValue(item, DublinCoreTerms, "modified"))),
                SourceFeedUrl = sourceFeedUrl,
                Id = id,
                IdIsPermaLink = idIsPermaLink,
                Categories = ParseCategories(item),
                Content = EmptyToNull(ElementValue(item, ContentModule, "encoded"))
            });
        }

        return items;
    }

    private static IReadOnlyList<HtmlSyndicationItem> ParseAtomItems(XElement root, Uri? baseUri, string? sourceFeedUrl) {
        List<HtmlSyndicationItem> items = new();
        foreach (XElement entry in root.Elements().Where(static element => string.Equals(element.Name.LocalName, "entry", StringComparison.OrdinalIgnoreCase))) {
            string link = GetAtomLink(entry, baseUri);
            items.Add(new HtmlSyndicationItem {
                Title = ElementValue(entry, "title"),
                Url = link,
                Summary = HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(entry, "summary"), ElementValue(entry, "content")),
                // Atom 0.3 feeds use issued and modified.
                Published = TryParseDate(HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(entry, "published"), ElementValue(entry, "issued"), ElementValue(entry, DublinCore, "date"))),
                Updated = TryParseDate(HtmlTextUtility.FirstNonEmptyTrimmed(ElementValue(entry, "updated"), ElementValue(entry, "modified"))),
                SourceFeedUrl = sourceFeedUrl,
                Id = EmptyToNull(ElementValue(entry, "id")),
                IdIsPermaLink = false,
                Categories = ParseCategories(entry),
                Content = AtomContent(FirstChild(entry, "content"))
            });
        }

        return items;
    }

    /// <summary>RSS category text or the Atom category term (label when there is no term), trimmed, in order, without duplicates.</summary>
    private static IReadOnlyList<string> ParseCategories(XElement parent) {
        List<string> categories = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement category in parent.Elements().Where(static element => string.Equals(element.Name.LocalName, "category", StringComparison.OrdinalIgnoreCase))) {
            string value = HtmlTextUtility.FirstNonEmptyTrimmed(category.Value, category.Attribute("term")?.Value ?? string.Empty, category.Attribute("label")?.Value ?? string.Empty);
            if (value.Length > 0 && seen.Add(value)) {
                categories.Add(value);
            }
        }

        return categories.Count == 0 ? Array.Empty<string>() : categories.ToArray();
    }

    /// <summary>The Atom content as the feed wrote it: text or HTML (unescaped once by XML), or the inner markup of an xhtml div.</summary>
    private static string? AtomContent(XElement? content) {
        if (content == null) {
            return null;
        }

        if (string.Equals(content.Attribute("type")?.Value?.Trim(), "xhtml", StringComparison.OrdinalIgnoreCase)) {
            XElement? wrapper = content.Elements().FirstOrDefault(static element => string.Equals(element.Name.LocalName, "div", StringComparison.OrdinalIgnoreCase));
            IEnumerable<XNode> nodes = wrapper?.Nodes() ?? content.Nodes();
            return EmptyToNull(string.Concat(nodes.Select(static node => node.ToString(SaveOptions.DisableFormatting))));
        }

        return EmptyToNull(content.Value);
    }

    private static string GetAtomLink(XElement entry, Uri? baseUri) {
        XElement? alternate = entry.Elements()
            .Where(static element => string.Equals(element.Name.LocalName, "link", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(static element => {
                XAttribute? rel = element.Attribute("rel");
                return rel == null || string.Equals(rel.Value, "alternate", StringComparison.OrdinalIgnoreCase);
            });

        if (alternate == null) return string.Empty;
        // Each xml:base is relative to the one around it.
        foreach (string declared in alternate.AncestorsAndSelf().Reverse().Select(static element => element.Attribute(XNamespace.Xml + "base")?.Value.Trim() ?? string.Empty)) {
            if (declared.Length > 0 && (baseUri == null ? HtmlUriUtility.TryCreateAbsolute(declared, out Uri? resolved) : Uri.TryCreate(baseUri, declared, out resolved))) {
                baseUri = resolved;
            }
        }

        return HtmlUriUtility.ResolveUrl(alternate.Attribute("href")?.Value ?? string.Empty, baseUri);
    }

    private static readonly XNamespace DublinCore = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace DublinCoreTerms = "http://purl.org/dc/terms/";
    private static readonly XNamespace ContentModule = "http://purl.org/rss/1.0/modules/content/";

    /// <summary>The trimmed value of the first child with this exact namespace and local name, or empty.</summary>
    private static string ElementValue(XElement parent, XNamespace ns, string localName) =>
        parent.Element(ns + localName)?.Value?.Trim() ?? string.Empty;

    private static string ElementValue(XElement parent, string localName) =>
        FirstChild(parent, localName)?.Value?.Trim() ?? string.Empty;

    private static XElement? FirstChild(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(child => string.Equals(child.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value!.Trim();

    private static DateTimeOffset? TryParseDate(string value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return null;
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)) {
            return parsed;
        }

        // RFC 822 zone names (PDT, UTC) and a wrong weekday defeat the general parser.
        if (HtmlDateParser.TryParse(value, out parsed)) {
            return parsed;
        }

        return null;
    }

    // Reads the visible text in order and stops once there is enough of it.
    private static string ReadContext(IElement source, int maximumLength) {
        StringBuilder text = new();
        Append(source);
        return Truncate(text.ToString().TrimEnd(), maximumLength);

        void Append(INode parent) {
            foreach (INode child in parent.ChildNodes) {
                if (text.Length > maximumLength) return;
                if (child is IText data) {
                    foreach (char value in data.Data) {
                        if (!char.IsWhiteSpace(value)) text.Append(value);
                        else if (text.Length > 0 && text[text.Length - 1] != ' ') text.Append(' ');
                    }
                } else if (child is IElement element && element.LocalName is not ("script" or "style" or "noscript" or "template" or "svg")) {
                    Append(element);
                }
            }
        }
    }

    private static string Truncate(string text, int maximumLength) =>
        text.Length > maximumLength ? text.Substring(0, maximumLength) : text;
}
