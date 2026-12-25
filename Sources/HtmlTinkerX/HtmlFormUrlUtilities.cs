using AngleSharp.Dom;
using System;

namespace HtmlTinkerX;

/// <summary>HTTP action resolution shared by form parsing and hidden-form relays.</summary>
internal static class HtmlFormUrlUtilities {
    internal static bool TryResolveAction(string action, Uri baseUri, out Uri actionUri) {
        if (string.IsNullOrWhiteSpace(action)) {
            actionUri = baseUri;
            return IsHttpUri(baseUri);
        }

        if (HtmlUriUtility.HasExplicitScheme(action)) {
            if (Uri.TryCreate(action, UriKind.Absolute, out Uri? absoluteUri)) {
                if (IsHttpUri(absoluteUri)) {
                    actionUri = absoluteUri;
                    return true;
                }

                actionUri = null!;
                return false;
            }

            actionUri = null!;
            return false;
        }

        if (Uri.TryCreate(baseUri, action, out Uri? resolved)) {
            actionUri = resolved;
            return IsHttpUri(resolved);
        }

        actionUri = null!;
        return false;
    }

    private static bool IsHttpUri(Uri uri) =>
        uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
        || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

}
