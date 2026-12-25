using System;
using AngleSharp.Dom;

namespace HtmlTinkerX;

/// <summary>
/// Shared rules for resolving and comparing the addresses found in pages.
/// </summary>
internal static class HtmlUriUtility {
    /// <summary>
    /// Determines whether two absolute URIs have the same scheme, canonical host, and effective port.
    /// </summary>
    internal static bool HasSameOrigin(Uri left, Uri right) {
        if (left == null) {
            throw new ArgumentNullException(nameof(left));
        }

        if (right == null) {
            throw new ArgumentNullException(nameof(right));
        }

        return left.IsAbsoluteUri
            && right.IsAbsoluteUri
            && string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.IdnHost, right.IdnHost, StringComparison.OrdinalIgnoreCase)
            && left.Port == right.Port;
    }

    /// <summary>
    /// Address that relative URLs of a document resolve against. Like a browser, it uses the first base element and ignores
    /// one that cannot be resolved or that uses data or javascript.
    /// </summary>
    internal static Uri? GetBaseUri(IDocument document, Uri? pageUri) {
        string? href = document.QuerySelector("base[href]")?.GetAttribute("href");
        if (string.IsNullOrWhiteSpace(href)) return pageUri;
        Uri? resolved;
        bool valid = pageUri == null ? TryCreateAbsolute(href!, out resolved) : Uri.TryCreate(pageUri, href!.Trim(), out resolved);
        return valid
            && !resolved!.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase)
            && !resolved.Scheme.Equals("javascript", StringComparison.OrdinalIgnoreCase) ? resolved : pageUri;
    }

    /// <summary>Resolves a URL from a page. Returns it as it was written when it cannot be resolved.</summary>
    internal static string ResolveUrl(string? value, Uri? baseUri) {
        string trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0) return string.Empty;
        if (TryCreateAbsolute(trimmed, out Uri? absolute)) return absolute!.AbsoluteUri;
        // A URL such as "https:app.js" is relative to a page with the same scheme.
        string normalized = trimmed.Replace('\\', '/');
        if (baseUri != null && Uri.TryCreate(baseUri, normalized, out Uri? resolved)) return resolved.AbsoluteUri;
        return trimmed[0] is '/' or '\\' ? normalized : trimmed;
    }

    /// <summary>
    /// Reads a URL that has its own scheme. Linux and macOS would otherwise take a path such as "/images/logo.png" for a file.
    /// </summary>
    internal static bool TryCreateAbsolute(string value, out Uri? uri) {
        uri = null;
        return HasExplicitScheme(value.Trim()) && Uri.TryCreate(value.Trim(), UriKind.Absolute, out uri);
    }

    internal static bool HasExplicitScheme(string value) {
        int colonIndex = value.IndexOf(':');
        if (colonIndex <= 0 || !char.IsLetter(value[0])) return false;
        for (int index = 0; index < colonIndex; index++) {
            char character = value[index];
            if (!char.IsLetterOrDigit(character) && character is not ('+' or '-' or '.')) return false;
        }

        return true;
    }
}
