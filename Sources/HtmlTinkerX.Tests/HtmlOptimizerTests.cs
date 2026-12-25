using HtmlTinkerX;
using NUglify.Html;
using System;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace HtmlTinkerX.Tests;

public class HtmlOptimizerTests {
    [Fact]
    public void OptimizeCss_MinifiesContent() {
        const string css = "body { color: red; }";
        string result = HtmlOptimizer.OptimizeCss(css);
        Assert.Equal("body{color:#f00}", result);
    }

    [Fact]
    public void OptimizeHtml_TreatAsDocumentMinifiesContent() {
        const string input = "<html><!--c--><body> <p>Hi</p></body></html>";
        string result = HtmlOptimizer.OptimizeHtml(input, false, treatAsDocument: true, removeComments: true);
        Assert.Equal("<html><body><p>Hi</p></body></html>", result);
    }

    [Fact]
    public void OptimizeHtml_PreservesMotw() {
        const string input = "<!-- saved from url=(0014)about:internet --><html><body>test</body></html>";
        string result = HtmlOptimizer.OptimizeHtml(input, false, treatAsDocument: true);
        Assert.StartsWith("<!-- saved from url=(0014)about:internet -->", result);
    }

    [Fact]
    public void OptimizeHtml_DoesNotWrapFragmentsByDefault() {
        const string input = "<tr></tr>";
        string result = HtmlOptimizer.OptimizeHtml(input, false);
        Assert.Equal("<tr></tr>", result);
    }

    [Fact]
    public void OptimizeHtml_PreservesCommentsByDefault() {
        const string input = "<html><!--c--><body>Hi</body></html>";
        string result = HtmlOptimizer.OptimizeHtml(input, false, treatAsDocument: true);
        Assert.Contains("<!--c-->", result);
    }

    [Fact]
    public void OptimizeHtml_RemoveCommentsWhenRequested() {
        const string input = "<html><!--c--><body>Hi</body></html>";
        string result = HtmlOptimizer.OptimizeHtml(input, false, treatAsDocument: true, removeComments: true);
        Assert.DoesNotContain("<!--c-->", result);
    }

    [Fact]
    public void OptimizeHtml_RemoveOptionalTagsWhenRequested() {
        const string input = "<html><body><p>Hi</p></body></html>";
        string result = HtmlOptimizer.OptimizeHtml(input, false, treatAsDocument: true, removeOptionalTags: true);
        Assert.DoesNotContain("</p>", result);
    }

    [Fact]
    public void OptimizeHtml_PreservesLiteralTrueValuesByDefault() {
        const string input = "<a hx-boost=true></a>";
        string result = HtmlOptimizer.OptimizeHtml(input, cssDecodeEscapes: false);

        Assert.Equal("<a hx-boost=true></a>", result);
    }

    [Fact]
    public void OptimizeHtml_ShortensOnlyBooleanAttributesWhenRequested() {
        const string hxInput = "<a hx-boost=true></a>";
        string defaultResult = HtmlOptimizer.OptimizeHtml(hxInput, cssDecodeEscapes: false);
        string hxShortened = HtmlOptimizer.OptimizeHtml(
            hxInput,
            cssDecodeEscapes: false,
            shortBooleanAttributes: true);

        const string booleanInput = "<input type=\"checkbox\" checked=\"checked\" />";
        string booleanShortened = HtmlOptimizer.OptimizeHtml(
            booleanInput,
            cssDecodeEscapes: false,
            shortBooleanAttributes: true);

        Assert.Equal("<a hx-boost=true></a>", defaultResult);
        Assert.Equal("<a hx-boost=true></a>", hxShortened);
        Assert.Equal("<input type=checkbox checked />", booleanShortened);
    }

    [Fact]
    public void CreateDefaultHtmlSettings_UsesSafeDefaults() {
        HtmlSettings settings = HtmlOptimizer.CreateDefaultHtmlSettings();

        Assert.False(settings.RemoveComments);
        Assert.False(settings.RemoveOptionalTags);
        Assert.True(settings.IsFragmentOnly);
        Assert.False(settings.ShortBooleanAttribute);
        Assert.False(settings.CssSettings.DecodeEscapes);
    }

    [Fact]
    public void OptimizeHtml_WithCustomSettingsHonorsNuGlifyOptions() {
        const string input = "<div hidden=\"hidden\" data-flag=\"value\"><!--comment--></div>";
        HtmlSettings settings = HtmlOptimizer.CreateDefaultHtmlSettings();
        settings.RemoveComments = true;
        settings.ShortBooleanAttribute = true;
        settings.RemoveAttributeQuotes = false;
        settings.AlphabeticallyOrderAttributes = true;

        string result = HtmlOptimizer.OptimizeHtml(input, settings);

        Assert.DoesNotContain("<!--comment-->", result);
        Assert.Contains("hidden", result);
        Assert.Contains("data-flag=\"value\"", result);
        Assert.StartsWith("<div", result);
    }

    [Fact]
    public void OptimizeJavaScript_MinifiesInput() {
        const string formatted = "(function() {\n    function main() {\n        var tabButtons = [].slice.call(document.querySelectorAll('ul.tab-nav li a.buttonTab'));\n        tabButtons.map(function(button) {\n            button.addEventListener('click', function() {\n                document.querySelector('li a.active.buttonTab').classList.remove('active');\n                button.classList.add('active');\n                document.querySelector('.tab-pane.active').classList.remove('active');\n                document.querySelector(button.getAttribute('href')).classList.add('active');\n            });\n        });\n    }\n    if (document.readyState !== 'loading') {\n        main();\n    } else {\n        document.addEventListener('DOMContentLoaded', main);\n    }\n})();";

        const string expected = "(function(){function n(){var n=[].slice.call(document.querySelectorAll(\"ul.tab-nav li a.buttonTab\"));n.map(function(n){n.addEventListener(\"click\",function(){document.querySelector(\"li a.active.buttonTab\").classList.remove(\"active\");n.classList.add(\"active\");document.querySelector(\".tab-pane.active\").classList.remove(\"active\");document.querySelector(n.getAttribute(\"href\")).classList.add(\"active\")})})}document.readyState!==\"loading\"?n():document.addEventListener(\"DOMContentLoaded\",n)})()";

        string result = HtmlOptimizer.OptimizeJavaScript(formatted);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task EmbedImagesAsDataUriAsync_ReplacesImageSources() {
        using var server = TestServerCompat.CreateTestServer(async ctx => {
            byte[] img = System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR4nGNgYAAAAAMAAWgmWQ0AAAAASUVORK5CYII=");
            ctx.Response.ContentType = "image/png";
            await ctx.Response.Body.WriteAsync(img, 0, img.Length);
        }, null, null);
        using HttpClient client = server.CreateClient();
        string html = $"<html><body><img src=\"{server.BaseAddress}image.png\" /></body></html>";

        string result = await HtmlOptimizer.EmbedImagesAsDataUriAsync(html, client: client);

        Assert.Contains("data:image/png;base64", result);
        Assert.DoesNotContain("image.png", result);
    }

    [Theory]
    [InlineData("function f(){", "}")]
    [InlineData("if(a)b();else ", "")]
    [InlineData("[", "]")]
    [InlineData("(", ")")]
    [InlineData("a{b:c;", "}")]
    public void DeeplyNestedCodeDoesNotOverflowTheStackOfTheMinifier(string open, string close) {
        string code = Repeat(open, 5000) + "1" + Repeat(close, 5000);
        string page = $"<p>Kept</p><script>{code}</script><style>{code}</style><a onclick=\"{code}\">Link</a>";

        Assert.NotNull(HtmlOptimizer.OptimizeJavaScript(code));
        Assert.NotNull(HtmlOptimizer.OptimizeCss(code));
        Assert.Contains("Kept", HtmlOptimizer.OptimizeHtml(page, cssDecodeEscapes: false));
        Assert.Contains("Kept", HtmlFormatter.FormatHtml(page));
    }

    [Fact]
    public void ALongTemplateDoesNotStopScriptsFromBeingMinified() {
        string template = Repeat("<div>row {{ value }}</div>", 1000);
        string html = $"<script type='text/template'>{template}</script><script>var value = [ 1 ] ;</script>";

        string result = HtmlOptimizer.OptimizeHtml(html, cssDecodeEscapes: false);

        Assert.Contains(template, result);
        Assert.Contains("var value=[1]", result);
    }

    [Fact]
    public void LongChainsOfBranchesAreStillMinified() {
        string script = Repeat("if (value === 1) { run( 1 ); } else ", 300) + "{ stop( ); }";

        string result = HtmlOptimizer.OptimizeJavaScript(script);

        Assert.DoesNotContain("run( 1 )", result);
        Assert.Contains("stop()", result);
    }

    [Fact]
    public void AScriptWithASyntaxErrorIsReturnedUnchanged() {
        const string script = "var first = ; function second ( ) { return 2 ; }";

        Assert.Equal(script, HtmlOptimizer.OptimizeJavaScript(script));
    }

    [Fact]
    public async Task EmbedImagesAsDataUriAsync_ResolvesRootRelativeSourcesAgainstTheBaseUrl() {
        using var server = TestServerCompat.CreateTestServer(async ctx => {
            // The test server also accepts file addresses, which have no host.
            ctx.Response.StatusCode = ctx.Request.Host.HasValue ? 200 : 404;
            ctx.Response.ContentType = "image/png";
            await ctx.Response.Body.WriteAsync(new byte[] { 1, 2, 3 }, 0, 3);
        }, null, null);
        using HttpClient client = server.CreateClient();

        string result = await HtmlOptimizer.EmbedImagesAsDataUriAsync("<img src='/image.png'>", server.BaseAddress + "page/", client);

        Assert.Contains("data:image/png;base64,AQID", result);
    }

    private static string Repeat(string value, int count) => string.Concat(Enumerable.Repeat(value, count));
}
