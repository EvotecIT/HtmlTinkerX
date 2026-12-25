using HtmlTinkerX;

namespace HtmlTinkerX.Tests;

public class HtmlWorkflowParserTests {
    [Fact]
    public void AnAssetUrlThatCannotBeResolvedDoesNotHideTheOthers() {
        const string html = "<script src='//'></script><script src='/app.js'></script><style>a { background: url(//); }</style>";

        IReadOnlyList<HtmlAssetReference> assets = HtmlWorkflowParser.SelectAssets(html, baseUri: new Uri("https://example.org/"));

        Assert.Contains(assets, static asset => asset.Url == "//" && !asset.IsValidUrl);
        Assert.Contains(assets, static asset => asset.ResolvedUrl == "https://example.org/app.js" && asset.IsValidUrl);
    }

    [Fact]
    public void MeasureCompatibilityReportsOnlyFieldsWithoutAReadableLabel() {
        const string html = """
            <label for="email">Email</label><input id="email" name="email">
            <span id="hint">Phone</span><input name="phone" aria-labelledby="missing hint">
            <label>City <input name="city"></label>
            <label for="blank"></label><input id="blank" name="blank">
            <label for="nowhere">Lost</label>
            <input id="email" name="copy">
            """;

        IReadOnlyList<HtmlCompatibilityFinding> findings = HtmlWorkflowParser.MeasureCompatibility(html);

        Assert.Equal("blank", Assert.Single(findings, static finding => finding.RuleId == "form-field-missing-label").Value);
        Assert.Equal("nowhere", Assert.Single(findings, static finding => finding.RuleId == "label-target-missing").Value);
        Assert.Equal(2, findings.Count(static finding => finding.RuleId == "duplicate-id"));
    }
}
