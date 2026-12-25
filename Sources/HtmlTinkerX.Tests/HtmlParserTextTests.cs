using HtmlTinkerX;
using Xunit;

namespace HtmlTinkerX.Tests;

public class HtmlParserTextTests {
    [Fact]
    public void ConvertToText_ReturnsExpectedText() {
        const string html = "<html><body><p>Hello <b>world</b></p></body></html>";
        string result = HtmlParserToText.ConvertToText(html).Trim();
        Assert.Equal("Hello world", result);
    }

    [Fact]
    public void StructuredTextKeepsSeparateCommandsIndentationAndSurroundingOrder() {
        const string commands = "Set-First -Enabled $true\nSet-Second -Enabled $true";
        const string registry = "[HKEY_LOCAL_MACHINE\\Software\\Example]\n    \"Enabled\"=dword:00000001";
        string html = "<p>Before commands</p><pre><code>" + commands + "</code></pre><pre>" + registry + "</pre><p>After registry</p>";

        string structured = HtmlParserToText.ConvertToText(html, preserveStructure: true).Replace("\r\n", "\n");

        Assert.Contains(commands, structured);
        Assert.Contains(registry, structured);
        Assert.Contains("Before commands", structured);
        Assert.True(structured.IndexOf("Before commands", System.StringComparison.Ordinal) < structured.IndexOf(commands, System.StringComparison.Ordinal));
        Assert.True(structured.IndexOf(commands, System.StringComparison.Ordinal) < structured.IndexOf(registry, System.StringComparison.Ordinal));
        Assert.True(structured.IndexOf(registry, System.StringComparison.Ordinal) < structured.IndexOf("After registry", System.StringComparison.Ordinal));
        string collapsed = HtmlParserToText.ConvertToText(html);
        Assert.Contains("Set-First -Enabled $true Set-Second -Enabled $true", collapsed);
        Assert.Contains("[HKEY_LOCAL_MACHINE\\Software\\Example] \"Enabled\"=dword:00000001", collapsed);
        Assert.DoesNotContain("\n", collapsed);
        Assert.Throws<System.ArgumentNullException>(() => HtmlParserToText.ConvertToText(null!, preserveStructure: true));
    }

    [Theory]
    [InlineData("<script>track()</script>Kept text", "Kept text")]
    [InlineData("<style>p{color:red}</style><p>Kept text</p>", "Kept text")]
    [InlineData("<!DOCTYPE html><title>Page</title><p>Kept text</p>", "Kept text")]
    [InlineData("<script>const x = '<body>';</script>Kept text", "Kept text")]
    [InlineData("<!-- <html> --><style>/* <head> */</style><p title=\"<body>\">Kept text</p>", "Kept text")]
    public void TextAfterLeadingHeadContentIsKept(string html, string expected) {
        Assert.Equal(expected, HtmlParserToText.ConvertToText(html).Trim());
        Assert.Equal(expected, HtmlParserToText.ConvertToText(html, preserveStructure: true).Trim());
    }

    [Theory]
    [InlineData("a<br>b", "a b")]
    [InlineData("<html><body><a>x</a><br/><a>y</a></body></html>", "x y")]
    [InlineData("a\0b<p>c</p>", "abc")]
    public void LineBreaksSeparateWordsAndNullCharactersDoNotEndTheText(string html, string expected) {
        Assert.Equal(expected, HtmlParserToText.ConvertToText(html).Trim());
    }

    [Theory]
    [InlineData("div")]
    [InlineData("custom-element")]
    [InlineData("p><span")]
    [InlineData("div></b")]
    [InlineData("thead")]
    public async System.Threading.Tasks.Task DeeplyNestedMarkupDoesNotOverflowTheStack(string tag) {
        string html = string.Concat(System.Linq.Enumerable.Repeat("<" + tag + ">", 20000)) + "deep";

        // Thread-pool threads have the smallest stack. An overflow would end the test process.
        await System.Threading.Tasks.Task.Run(() => {
            Assert.Equal("deep", HtmlParserToText.ConvertToText(html).Trim());
            Assert.Equal(html, HtmlFormatter.FormatHtml(html));
            Assert.Equal(html, HtmlOptimizer.OptimizeHtml(html, HtmlOptimizer.CreateDefaultHtmlSettings()));
        });
    }

    [Theory]
    [InlineData("textarea")]
    [InlineData("title")]
    public async System.Threading.Tasks.Task ManyTagsInsideATextElementDoNotOverflowTheStack(string tag) {
        string html = $"<{tag}>{string.Concat(System.Linq.Enumerable.Repeat("<div>", 20000))}</{tag}><p>Kept</p>";

        await System.Threading.Tasks.Task.Run(() => {
            Assert.Contains("Kept", HtmlParserToText.ConvertToText(html));
            Assert.Equal(html, HtmlFormatter.FormatHtml(html));
        });
    }

    [Fact]
    public void LongFlatMarkupIsNotTakenForDeepNesting() {
        string html = string.Concat(System.Linq.Enumerable.Repeat("<p>a<br><img src=\"a>b\"><!-- <div> --></p><div><span>b</div><script>'<div>'</script>", 1000));

        Assert.DoesNotContain("<!--", HtmlFormatter.FormatHtml(html, removeComments: true));
    }

    [Theory]
    [InlineData("<pre>")]
    [InlineData("<listing class='a>b'>")]
    [InlineData("</>")]
    [InlineData("<template>")]
    [InlineData("<template><!--</template>-->")]
    public async System.Threading.Tasks.Task RepeatedTagsDoNotOverflowTheStackOfTheParser(string tag) {
        string html = string.Concat(System.Linq.Enumerable.Repeat(tag, 20000)) + "<p>end";

        await System.Threading.Tasks.Task.Run(() => {
            using AngleSharp.Dom.IDocument document = HtmlParser.ParseWithAngleSharp(html);
            string written = document.DocumentElement.OuterHtml;
            // Templates below the limit are emptied, together with the text inside them.
            Assert.Equal(!tag.StartsWith("<template>"), written.Contains("end"));
        });
    }

    [Fact]
    public void ManyTagsAndTagsWrittenAsTextAreParsedUnchanged() {
        string text = string.Concat(System.Linq.Enumerable.Repeat("</><pre><template>", 1000));
        string html = $"<script>\"{text}\"</script><textarea>{text}</textarea>"
            + string.Concat(System.Linq.Enumerable.Repeat("<div><template><b>x</b></template><pre>a\n  b</pre></div>", 1000));

        using AngleSharp.Dom.IDocument document = HtmlParser.ParseWithAngleSharp("<body>" + html);

        Assert.Equal("\"" + text + "\"", document.QuerySelector("script")!.TextContent);
        Assert.Equal(text, document.QuerySelector("textarea")!.TextContent);
        Assert.EndsWith("<div><template><b>x</b></template><pre>a\n  b</pre></div>", document.Body!.InnerHtml);
    }

    [Fact]
    public void ClosedTemplatesKeepTheirContentHidden() {
        string html = string.Concat(System.Linq.Enumerable.Repeat("<template>", 3000)) + string.Concat(System.Linq.Enumerable.Repeat("</template>", 2999))
            + "<p>hidden</p></template><p>visible</p>";

        Assert.Equal("visible", HtmlParserToText.ConvertFragmentToText("<body>" + html));
    }

    [Fact]
    public void AnExcessiveNumberOfRecursiveTagsIsAnOrdinaryError() {
        string html = string.Concat(System.Linq.Enumerable.Repeat("<pre>", 25001));

        Assert.Throws<System.IO.InvalidDataException>(() => HtmlParser.ParseWithAngleSharp(html));
    }
}
