using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace HtmlTinkerX;

/// <summary>
/// Reads feeds and sitemaps that are not well-formed XML but whose meaning is clear. Every repair keeps the content:
/// a document that is cut off, or that is not a feed or sitemap at all, still fails.
/// </summary>
internal static class HtmlXmlRepair {
    private static readonly string[] Roots = { "rss", "RDF", "feed", "urlset", "sitemapindex" };
    private static readonly string[] MarkupElements = { "description", "summary", "content", "content:encoded", "title" };

    private static readonly Dictionary<string, string> KnownPrefixes = new(StringComparer.Ordinal) {
        ["atom"] = "http://www.w3.org/2005/Atom",
        ["content"] = "http://purl.org/rss/1.0/modules/content/",
        ["dc"] = "http://purl.org/dc/elements/1.1/",
        ["dcterms"] = "http://purl.org/dc/terms/",
        ["media"] = "http://search.yahoo.com/mrss/",
        ["rdf"] = "http://www.w3.org/1999/02/22-rdf-syntax-ns#"
    };

    // Every part before the root is atomic, so a malformed document cannot be split up in many ways.
    private static readonly Regex RootTag = new(@"\A(?>\s+|<\?.*?\?>|<!--.*?-->|<!DOCTYPE[^>\[]*(?:\[.*?\]\s*)?>)*<(?<name>(?:[\w.-]+:)?(?<local>[\w.-]+))[\s>]",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Prefix = new(@"(?:</?|\s)(?<prefix>[A-Za-z_][\w.-]*):[A-Za-z_]", RegexOptions.CultureInvariant);
    private static readonly Regex Structure = new(@"\G</?(?:[\w.-]+:)?(?:item|entry|channel|feed|rss|RDF)[\s/>]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex Entity = new(@"\G&(?:#(?<decimal>[0-9]{1,7})|#[xX](?<hex>[0-9A-Fa-f]{1,6})|(?<name>[A-Za-z][A-Za-z0-9]{1,31}));", RegexOptions.CultureInvariant);

    /// <summary>Loads the XML as it is and repairs it only when that fails.</summary>
    /// <exception cref="XmlException">The original error, when the document cannot be read without losing content.</exception>
    internal static XDocument Load(string xml, DtdProcessing dtdProcessing) {
        try {
            return HtmlXmlLoader.Load(xml, dtdProcessing, LoadOptions.PreserveWhitespace);
        } catch (XmlException) {
            string repaired = RepairCharacters(xml);
            Match root = RootTag.Match(repaired);
            if (!root.Success || !Roots.Contains(root.Groups["local"].Value, StringComparer.OrdinalIgnoreCase)) throw;

            // Scripts and notices that a server adds after the document are not part of it.
            string end = "</" + root.Groups["name"].Value + ">";
            int endPosition = repaired.LastIndexOf(end, StringComparison.Ordinal);
            if (endPosition < 0) throw;
            repaired = repaired.Substring(0, endPosition + end.Length);
            XmlParserContext context = CreateContext(repaired);
            if (TryLoad(repaired, dtdProcessing, context, out XDocument? document)
                || TryLoad(EscapeMarkup(repaired, context), dtdProcessing, context, out document)) return document!;
            throw;
        }
    }

    private static bool TryLoad(string xml, DtdProcessing dtdProcessing, XmlParserContext context, out XDocument? document) {
        try {
            document = HtmlXmlLoader.Load(xml, dtdProcessing, LoadOptions.PreserveWhitespace, context);
            return true;
        } catch (XmlException) {
            document = null;
            return false;
        }
    }

    // Removes characters that XML cannot contain, and writes HTML entities and lone ampersands as XML.
    private static string RepairCharacters(string xml) {
        StringBuilder result = new(xml.Length + 64);
        int position = 0;
        while (position < xml.Length && (char.IsWhiteSpace(xml[position]) || xml[position] is '\uFEFF' or '\0')) position++;
        int verbatimEnd = position;
        for (; position < xml.Length; position++) {
            char value = xml[position];
            if (char.IsHighSurrogate(value) && position + 1 < xml.Length && char.IsLowSurrogate(xml[position + 1])) {
                result.Append(value).Append(xml[++position]);
                continue;
            }

            if (!XmlConvert.IsXmlChar(value)) continue;
            if (position >= verbatimEnd && value == '<') {
                verbatimEnd = Math.Max(FindEnd(xml, position, "<![CDATA[", "]]>"), Math.Max(FindEnd(xml, position, "<!--", "-->"), position));
            }

            if (value != '&' || position < verbatimEnd) {
                result.Append(value);
                continue;
            }

            Match entity = Entity.Match(xml, position);
            if (!entity.Success) {
                result.Append("&amp;");
                continue;
            }

            position += entity.Length - 1;
            string name = entity.Groups["name"].Value;
            if (name.Length > 0) {
                string decoded = name is "amp" or "lt" or "gt" or "quot" or "apos" ? entity.Value : WebUtility.HtmlDecode(entity.Value);
                // An entity that HTML does not know may be declared in the DTD, which is not read, so it stays an error.
                result.Append(decoded);
            } else {
                int code = entity.Groups["decimal"].Success
                    ? int.Parse(entity.Groups["decimal"].Value, CultureInfo.InvariantCulture)
                    : int.Parse(entity.Groups["hex"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (code is >= 0x10000 and <= 0x10FFFF || (code <= 0xFFFF && XmlConvert.IsXmlChar((char)code))) result.Append(entity.Value);
            }
        }

        return result.ToString();
    }

    private static int FindEnd(string xml, int position, string start, string end) {
        if (string.CompareOrdinal(xml, position, start, 0, start.Length) != 0) return -1;
        int found = xml.IndexOf(end, position + start.Length, StringComparison.Ordinal);
        return found < 0 ? xml.Length : found + end.Length;
    }

    // Prefixes used without a declaration. Declarations in the document take precedence over these.
    private static XmlParserContext CreateContext(string xml) {
        NameTable names = new();
        XmlNamespaceManager namespaces = new(names);
        foreach (string prefix in Prefix.Matches(xml).Cast<Match>().Select(static match => match.Groups["prefix"].Value).Distinct(StringComparer.Ordinal)) {
            if (prefix.StartsWith("xml", StringComparison.OrdinalIgnoreCase)) continue;
            namespaces.AddNamespace(prefix, KnownPrefixes.TryGetValue(prefix, out string? uri) ? uri : "urn:undeclared:" + prefix);
        }

        return new XmlParserContext(names, namespaces, null, XmlSpace.None);
    }

    // Some feeds put HTML into text elements without escaping it, where a <br> or a missing </p> breaks the document.
    private static string EscapeMarkup(string xml, XmlParserContext context) {
        StringBuilder result = new(xml.Length + 64);
        int copied = 0;
        for (int position = NextTag(xml, 0); position >= 0; position = NextTag(xml, position)) {
            string? name = MarkupElements.FirstOrDefault(name => IsTag(xml, position + 1, name));
            int start = xml.IndexOf('>', position) + 1;
            if (start == 0) break;
            position = start;
            if (name == null || xml[start - 2] == '/') continue;

            int end = NextTag(xml, start);
            while (end >= 0 && !(xml[end + 1] == '/' && IsTag(xml, end + 2, name))) {
                // The element was never closed. Escaping up to a later end tag would hide the items between them.
                if (Structure.Match(xml, end).Success) return xml;
                end = NextTag(xml, end + 1);
            }

            if (end < 0) break;
            string content = xml.Substring(start, end - start);
            if (content.IndexOf('<') >= 0 && content.IndexOf("<![CDATA[", StringComparison.Ordinal) < 0 && !IsWellFormed(content, context)) {
                result.Append(xml, copied, start - copied).Append(content.Replace("&", "&amp;").Replace("<", "&lt;"));
                copied = end;
            }

            position = end + 1;
        }

        return copied == 0 ? xml : result.Append(xml, copied, xml.Length - copied).ToString();
    }

    // The next "<" that is markup, which it is not inside CDATA, comments and processing instructions.
    private static int NextTag(string xml, int position) {
        while ((position = xml.IndexOf('<', position)) >= 0 && position < xml.Length - 1) {
            int end = Math.Max(FindEnd(xml, position, "<?", "?>"),
                Math.Max(FindEnd(xml, position, "<![CDATA[", "]]>"), FindEnd(xml, position, "<!--", "-->")));
            if (end < 0) return position;
            position = end;
        }

        return -1;
    }

    private static bool IsTag(string xml, int position, string name) =>
        string.CompareOrdinal(xml, position, name, 0, name.Length) == 0
        && position + name.Length < xml.Length
        && (xml[position + name.Length] is '>' or '/' || char.IsWhiteSpace(xml[position + name.Length]));

    private static bool IsWellFormed(string content, XmlParserContext context) {
        XmlReaderSettings settings = new() { ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        try {
            using StringReader text = new(content);
            using XmlReader reader = XmlReader.Create(text, settings, context);
            while (reader.Read()) { }
            return true;
        } catch (XmlException) {
            return false;
        }
    }
}
