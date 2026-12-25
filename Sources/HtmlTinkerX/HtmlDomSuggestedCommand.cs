using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HtmlTinkerX;

/// <summary>Suggested-command formatting for static DOM selector discovery.</summary>
public static partial class HtmlDomExtraction {
    private static void EnsureUniquePropertyNames(IReadOnlyList<HtmlDomSelectorFieldCandidate> fields) {
        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        foreach (HtmlDomSelectorFieldCandidate field in fields) {
            string baseName = string.IsNullOrWhiteSpace(field.Name) ? "Value" : field.Name;
            if (!counts.TryGetValue(baseName, out int count)) {
                counts[baseName] = 1;
                field.Name = baseName;
                continue;
            }

            count++;
            counts[baseName] = count;
            field.Name = baseName + count;
        }
    }

    private static SuggestedCommandBuildResult BuildSuggestedCommand(
        string itemSelector,
        IReadOnlyList<HtmlDomSelectorFieldCandidate> fields,
        HtmlDomCommandSource source) {
        SuggestedCommandBuildResult sourceResult = BuildCommandSource(source);
        StringBuilder builder = new();
        builder.Append("Select-HtmlData ")
            .Append(sourceResult.Command)
            .Append(" -ItemSelector '")
            .Append(EscapePowerShellSingleQuotedString(itemSelector))
            .AppendLine("' -Property @{");
        foreach (HtmlDomSelectorFieldCandidate field in fields
            .Where(IsUsefulSuggestedField)
            .OrderBy(GetSuggestedFieldOrder)
            .ThenByDescending(static field => field.Score)
            .Take(8)) {
            builder.Append("    ").Append(field.Name).Append(" = ");
            bool hasAttribute = !string.IsNullOrWhiteSpace(field.Attribute);
            if (!hasAttribute && !field.MultiplePerItem) {
                builder.Append('\'')
                    .Append(EscapePowerShellSingleQuotedString(field.Selector))
                    .AppendLine("'");
                continue;
            }

            builder.Append("@{ Selector = '").Append(EscapePowerShellSingleQuotedString(field.Selector)).Append('\'');
            if (hasAttribute) {
                builder.Append("; Attribute = '").Append(EscapePowerShellSingleQuotedString(field.Attribute)).Append('\'');
            }

            if (field.MultiplePerItem) builder.Append("; All = $true");
            builder.AppendLine(" }");
        }

        sourceResult.Command = builder.Append('}').ToString();
        return sourceResult;
    }

    private static SuggestedCommandBuildResult BuildCommandSource(HtmlDomCommandSource source) {
        StringBuilder builder = new();
        List<string> prerequisites = new();
        if (source.Url != null) {
            if (!HasSensitiveValue(source.Url)) {
                builder.Append("-Url '")
                    .Append(EscapePowerShellSingleQuotedString(source.Url.AbsoluteUri))
                    .Append('\'');
            } else {
                builder.Append("-Url $Url");
                prerequisites.Add("set $Url to the original URL because it contains sensitive values");
            }
        } else if (!string.IsNullOrWhiteSpace(source.Path)) {
            builder.Append("-Path '")
                .Append(EscapePowerShellSingleQuotedString(source.Path!))
                .Append('\'');
        } else {
            string expression = string.IsNullOrWhiteSpace(source.ContentExpression)
                ? "$html"
                : source.ContentExpression;
            builder.Append("-Content ").Append(expression);
            prerequisites.Add($"set {expression} to the HTML content");
        }

        if (source.BaseUri != null && source.BaseUri != source.Url) {
            if (!HasSensitiveValue(source.BaseUri)) {
                builder.Append(" -BaseUrl '").Append(EscapePowerShellSingleQuotedString(source.BaseUri.AbsoluteUri)).Append('\'');
            } else {
                builder.Append(" -BaseUrl $BaseUrl");
                prerequisites.Add("set $BaseUrl to the original base URL because it contains sensitive values");
            }
        }

        if (!string.IsNullOrWhiteSpace(source.UserAgent)) {
            builder.Append(" -UserAgent '")
                .Append(EscapePowerShellSingleQuotedString(source.UserAgent!))
                .Append('\'');
        }

        if (source.UsesProxyVariable || !string.IsNullOrWhiteSpace(source.Proxy)) {
            // "user:password@host:8080" has no scheme, so Uri would take the user name for one.
            if (!source.UsesProxyVariable && source.Proxy!.IndexOf('@') < 0) {
                builder.Append(" -Proxy '")
                    .Append(EscapePowerShellSingleQuotedString(source.Proxy!))
                    .Append('\'');
            } else {
                builder.Append(" -Proxy $Proxy");
                prerequisites.Add("set $Proxy to the proxy address");
            }
        }
        if (source.UsesProxyCredential) {
            builder.Append(" -ProxyCredential $ProxyCredential");
            prerequisites.Add("set $ProxyCredential to the proxy credential");
        }
        if (source.UsesHeaders) {
            builder.Append(" -Header $Header");
            prerequisites.Add("set $Header to the request headers");
        }

        if (source.RetryCount != null) builder.Append(" -RetryCount ").Append(source.RetryCount.Value);
        if (source.BrowserHeaders) builder.Append(" -BrowserHeaders");
        if (source.RenderWhenBlocked) builder.Append(" -RenderWhenBlocked");
        if (source.ResumeInBrowser) builder.Append(" -ResumeInBrowser");
        if (source.ResumeTimeoutSeconds != null) builder.Append(" -ResumeTimeoutSeconds ").Append(source.ResumeTimeoutSeconds.Value);
        if (!string.IsNullOrWhiteSpace(source.ReplayCache)) {
            builder.Append(" -ReplayCache '").Append(EscapePowerShellSingleQuotedString(source.ReplayCache!)).Append('\'');
        }
        if (source.UsesCdpEndpointUrl) {
            builder.Append(" -CdpEndpointUrl $CdpEndpointUrl");
            prerequisites.Add("set $CdpEndpointUrl to the address of your running browser");
        }

        return new SuggestedCommandBuildResult {
            Command = builder.ToString(),
            IsReplayable = prerequisites.Count == 0,
            Note = prerequisites.Count == 0
                ? string.Empty
                : "Secure command template: " + string.Join("; ", prerequisites) + "."
        };
    }

    private static bool HasSensitiveValue(Uri uri) =>
        uri.IsAbsoluteUri && (uri.UserInfo.Length > 0
            || !HtmlSensitiveValueRedactor.RedactSensitiveQueryValues(uri.AbsoluteUri).Equals(uri.AbsoluteUri, StringComparison.Ordinal));

    private static bool IsUsefulSuggestedField(HtmlDomSelectorFieldCandidate field) {
        if (ContainsSemanticToken(field.Name, "Fraction", "Separator", "Currency", "Whole")) {
            return false;
        }

        return !Regex.IsMatch(field.Name, @"\d+$", RegexOptions.CultureInvariant)
            || field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase);
    }

    private static int GetSuggestedFieldOrder(HtmlDomSelectorFieldCandidate field) {
        if (ContainsSemanticToken(field.Name, "Title", "Name", "Heading")) return 0;
        if (field.Name.Equals("SellPrice", StringComparison.OrdinalIgnoreCase)) return 1;
        if (ContainsSemanticToken(field.Name, "Price", "Amount", "Cost")) return 2;
        if (field.Attribute.Equals("href", StringComparison.OrdinalIgnoreCase)) return 3;
        if (field.Attribute.Equals("src", StringComparison.OrdinalIgnoreCase)
            || field.Attribute.Equals("data-src", StringComparison.OrdinalIgnoreCase)) return 4;
        return 5;
    }

    // PowerShell also ends a single-quoted string at the typographic quotes U+2018 to U+201B, and page content can contain them.
    private static string EscapePowerShellSingleQuotedString(string value) =>
        Regex.Replace(value ?? string.Empty, "['\u2018-\u201B]", "$0$0");

    private sealed class SuggestedCommandBuildResult {
        internal string Command { get; set; } = string.Empty;
        internal bool IsReplayable { get; set; }
        internal string Note { get; set; } = string.Empty;
    }
}
