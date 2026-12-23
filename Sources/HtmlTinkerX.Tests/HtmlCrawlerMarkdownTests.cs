using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading.Tasks;
using OfficeIMO;
using OfficeIMO.Markdown;
using OfficeIMO.Markdown.Html;
using Xunit;

namespace HtmlTinkerX.Tests;

public partial class HtmlCrawlerMarkdownTests {
    private static readonly Regex LocalhostPortRegex = new(@"http://localhost:\d+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static int GetFreePort() {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static HttpListener StartServer(Dictionary<string, string> responses, out string rootUrl) {
        int port = GetFreePort();
        rootUrl = $"http://localhost:{port}/";
        HttpListener listener = new();
        listener.Prefixes.Add(rootUrl);
        listener.Start();

        _ = Task.Run(async () => {
            try {
                while (listener.IsListening) {
                    HttpListenerContext context = await listener.GetContextAsync().ConfigureAwait(false);
                    string key = context.Request.RawUrl ?? "/";
                    if (responses.TryGetValue(key, out string? html)) {
                        byte[] data = Encoding.UTF8.GetBytes(html);
                        context.Response.ContentType = "text/html; charset=utf-8";
                        context.Response.ContentLength64 = data.Length;
                        await context.Response.OutputStream.WriteAsync(data, 0, data.Length).ConfigureAwait(false);
                    } else {
                        context.Response.StatusCode = 404;
                    }

                    context.Response.OutputStream.Close();
                }
            } catch (HttpListenerException) {
            } catch (ObjectDisposedException) {
            }
        });

        return listener;
    }

    private static void DisposeListenerSafely(HttpListener listener) {
        try {
            listener.Stop();
        } catch (HttpListenerException) {
        } catch (ObjectDisposedException) {
        }

        try {
            listener.Close();
        } catch (HttpListenerException) {
        } catch (ObjectDisposedException) {
        }
    }

    [Fact]
    public async Task CrawlAsync_IncludeMarkdown_PopulatesMarkdownAndPersistsFile() {
        Dictionary<string, string> responses = new() {
            ["/"] = "<html><head><title>Home</title></head><body><main><h1>Hello</h1><p>World with <strong>bold</strong> and <a href='/docs/start'>link</a>.</p><ul><li>One</li><li>Two</li></ul></main></body></html>"
        };

        HttpListener server = StartServer(responses, out string rootUrl);
        string outputPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(rootUrl, new HtmlCrawlOptions {
                MaxDepth = 0,
                MaxPages = 1,
                Selector = "main",
                IncludeMarkdown = true,
                OutputPath = outputPath
            });

            HtmlCrawlPage page = Assert.Single(result.Pages);
            Assert.Contains("# Hello", page.Markdown);
            Assert.Contains("World", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("**bold**", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("[link](", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("http://localhost", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("- One", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("- Two", page.Markdown, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(page.MarkdownPath));
            Assert.True(File.Exists(page.MarkdownPath!));

            string manifest = File.ReadAllText(page.ManifestPath!);
            Assert.Contains("MarkdownPath", manifest, StringComparison.Ordinal);
        } finally {
            DisposeListenerSafely(server);
            if (Directory.Exists(outputPath)) {
                Directory.Delete(outputPath, recursive: true);
            }
        }
    }

    [Fact]
    public void HtmlParser_ConvertToMarkdown_UsesSharedMarkdownConverter() {
        const string html = """
<main>
  <h1>Hello</h1>
  <p>Read the <a href="/docs/start">docs</a>.</p>
</main>
""";

        string markdown = HtmlParser.ConvertToMarkdown(html, "https://example.com/app/page.html");

        Assert.Contains("# Hello", markdown, StringComparison.Ordinal);
        Assert.Contains("[docs](https://example.com/docs/start)", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void HtmlParserToMarkdown_ConvertToMarkdownDocument_ExposesPublicDocumentModel() {
        const string html = """
<main>
  <h2>Details</h2>
  <p>Converted from HTML.</p>
</main>
""";

        using MarkdownDocument document = HtmlParserToMarkdown.ConvertToMarkdownDocument(html, "https://example.com/app/page.html");
        string markdown = document.ToMarkdown();

        Assert.Contains("## Details", markdown, StringComparison.Ordinal);
        Assert.Contains("Converted from HTML.", markdown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MarkdownImageRenderingMode.PortableMarkdown)]
    [InlineData(MarkdownImageRenderingMode.RichMarkdown)]
    [InlineData(MarkdownImageRenderingMode.Html)]
    public void ConvertToMarkdown_CanSwitchImageRenderingModes(MarkdownImageRenderingMode imageMode) {
        const string html = """
<main>
  <figure>
    <a href="/gallery/hero" title="Open photo">
      <img src="/img/hero.png" alt="Hero" title="View hero" width="256" height="128" />
    </a>
    <figcaption>Hero image</figcaption>
  </figure>
</main>
""";

        string markdown = HtmlMarkdownConverterAdapter.ConvertToMarkdown(html, "https://example.com/docs/start", imageMode);

        switch (imageMode) {
            case MarkdownImageRenderingMode.PortableMarkdown:
                Assert.Contains("[![Hero](https://example.com/img/hero.png \"View hero\")](https://example.com/gallery/hero \"Open photo\")", markdown, StringComparison.Ordinal);
                Assert.DoesNotContain("{width=", markdown, StringComparison.Ordinal);
                Assert.DoesNotContain("<img ", markdown, StringComparison.Ordinal);
                break;
            case MarkdownImageRenderingMode.RichMarkdown:
                Assert.Contains("[![Hero](https://example.com/img/hero.png \"View hero\")](https://example.com/gallery/hero \"Open photo\"){width=256 height=128}", markdown, StringComparison.Ordinal);
                break;
            case MarkdownImageRenderingMode.Html:
                Assert.Contains("<a href=\"https://example.com/gallery/hero\" title=\"Open photo\">", markdown, StringComparison.Ordinal);
                Assert.Contains("<img src=\"https://example.com/img/hero.png\" alt=\"Hero\" title=\"View hero\" width=\"256\" height=\"128\"", markdown, StringComparison.Ordinal);
                Assert.DoesNotContain("{width=", markdown, StringComparison.Ordinal);
                break;
        }

        Assert.Contains("Hero image", markdown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HtmlMarkdownProfile.Portable)]
    [InlineData(HtmlMarkdownProfile.OfficeIMO)]
    public void ConvertToMarkdown_CanSwitchMarkdownProfiles(HtmlMarkdownProfile markdownProfile) {
        const string html = """
<main>
  <blockquote class="callout note">
    <p><strong>Important</strong></p>
    <p>Body</p>
  </blockquote>
</main>
""";

        string markdown = HtmlMarkdownConverterAdapter.ConvertToMarkdown(
            html,
            "https://example.com/docs/start",
            MarkdownImageRenderingMode.PortableMarkdown,
            MarkdownHtmlListingCardMetadataMode.SuppressInRepeatedCards,
            markdownProfile);

        if (markdownProfile == HtmlMarkdownProfile.OfficeIMO) {
            Assert.Contains("[!NOTE] Important", markdown, StringComparison.Ordinal);
        } else {
            Assert.DoesNotContain("[!NOTE]", markdown, StringComparison.Ordinal);
            Assert.Contains("Important", markdown, StringComparison.Ordinal);
            Assert.Contains("> Body", markdown, StringComparison.Ordinal);
        }

        Assert.Contains("Body", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CrawlAsync_IncludeMarkdown_DefaultPortableMode_OmitsImageSizeSuffixes() {
        Dictionary<string, string> responses = new() {
            ["/"] = """
<html>
  <body>
    <main>
      <figure>
        <img src="/img/hero.png" alt="Hero" title="View hero" width="256" height="128" />
        <figcaption>Hero image</figcaption>
      </figure>
    </main>
  </body>
</html>
"""
        };

        HttpListener server = StartServer(responses, out string rootUrl);
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(rootUrl, new HtmlCrawlOptions {
                MaxDepth = 0,
                MaxPages = 1,
                Selector = "main",
                IncludeMarkdown = true
            });

            HtmlCrawlPage page = Assert.Single(result.Pages);
            Assert.Contains("![Hero](http://localhost", page.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain("{width=", page.Markdown, StringComparison.Ordinal);
        } finally {
            DisposeListenerSafely(server);
        }
    }

    [Fact]
    public async Task CrawlAsync_IncludeMarkdown_CanEmitRichMarkdownImageSizes() {
        Dictionary<string, string> responses = new() {
            ["/"] = """
<html>
  <body>
    <main>
      <figure>
        <img src="/img/hero.png" alt="Hero" title="View hero" width="256" height="128" />
        <figcaption>Hero image</figcaption>
      </figure>
    </main>
  </body>
</html>
"""
        };

        HttpListener server = StartServer(responses, out string rootUrl);
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(rootUrl, new HtmlCrawlOptions {
                MaxDepth = 0,
                MaxPages = 1,
                Selector = "main",
                IncludeMarkdown = true,
                MarkdownImageMode = MarkdownImageRenderingMode.RichMarkdown
            });

            HtmlCrawlPage page = Assert.Single(result.Pages);
            Assert.Contains("{width=256 height=128}", page.Markdown, StringComparison.Ordinal);
        } finally {
            DisposeListenerSafely(server);
        }
    }

    [Fact]
    public async Task CrawlAsync_IncludeMarkdown_CanOptIntoOfficeImoMarkdownProfile() {
        Dictionary<string, string> responses = new() {
            ["/"] = """
<html>
  <body>
    <main>
      <blockquote class="callout note">
        <p><strong>Important</strong></p>
        <p>Body</p>
      </blockquote>
    </main>
  </body>
</html>
"""
        };

        HttpListener server = StartServer(responses, out string rootUrl);
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(rootUrl, new HtmlCrawlOptions {
                MaxDepth = 0,
                MaxPages = 1,
                Selector = "main",
                IncludeMarkdown = true,
                MarkdownProfile = HtmlMarkdownProfile.OfficeIMO
            });

            HtmlCrawlPage page = Assert.Single(result.Pages);
            Assert.Equal(HtmlMarkdownProfile.OfficeIMO, result.MarkdownProfile);
            Assert.Equal(HtmlMarkdownProfile.OfficeIMO, result.Summary.MarkdownProfile);
            Assert.Contains("[!NOTE] Important", page.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(
                result.Summary.GuidanceNotes,
                note => note.Contains("portable profile", StringComparison.OrdinalIgnoreCase));
        } finally {
            DisposeListenerSafely(server);
        }
    }

    [Fact]
    public async Task CrawlAsync_IncludeMarkdown_OfficeImoProfile_RoundTrips_SharedVisualHostsFixture_Into_GenericSemanticFences() {
        Dictionary<string, string> responses = new() {
            ["/"] = ReadFixture("officeimo-shared-visual-hosts.html")
        };

        HttpListener server = StartServer(responses, out string rootUrl);
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(rootUrl, new HtmlCrawlOptions {
                MaxDepth = 0,
                MaxPages = 1,
                Selector = "main",
                IncludeMarkdown = true,
                MarkdownProfile = HtmlMarkdownProfile.OfficeIMO
            });

            HtmlCrawlPage page = Assert.Single(result.Pages);
            Assert.Equal(HtmlMarkdownProfile.OfficeIMO, result.MarkdownProfile);
            Assert.Equal(HtmlMarkdownProfile.OfficeIMO, result.Summary.MarkdownProfile);
            AssertMarkdownSnapshot("officeimo-shared-visual-hosts.markdown.snapshot.txt", page.Markdown);
        } finally {
            DisposeListenerSafely(server);
        }
    }

    [Fact]
    public void ConvertToMarkdown_CanSuppress_Repeated_Listing_Card_Metadata() {
        const string html = """
<main>
  <div class="blog-feed">
    <article class="post-card">
      <div class="post-date">15 June</div>
      <div class="post-time">21:52</div>
      <div class="entry-meta"><span class="post-meta-author">By Przemyslaw Klys</span></div>
      <div class="post-title"><h3><a href="/post-one" rel="bookmark">15 Jun: First post</a></h3></div>
      <div class="summary"><p>First summary.</p></div>
      <div class="post-read-more"><a href="/post-one">Read More</a></div>
    </article>
    <article class="post-card">
      <div class="post-date">14 June</div>
      <div class="post-time">19:20</div>
      <div class="entry-meta"><span class="post-meta-author">By Another Author</span></div>
      <div class="post-title"><h3><a href="/post-two" rel="bookmark">14 Jun: Second post</a></h3></div>
      <div class="summary"><p>Second summary.</p></div>
      <div class="post-read-more"><a href="/post-two">Read More</a></div>
    </article>
  </div>
</main>
""";

        string markdown = HtmlMarkdownConverterAdapter.ConvertToMarkdown(
            html,
            "https://example.com/",
            MarkdownImageRenderingMode.PortableMarkdown,
            MarkdownHtmlListingCardMetadataMode.SuppressInRepeatedCards);

        Assert.DoesNotContain("15 June", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("21:52", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("By Przemyslaw Klys", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("[Read More](https://example.com/post-one)", markdown, StringComparison.Ordinal);
        Assert.Contains("[15 Jun: First post](https://example.com/post-one)", markdown, StringComparison.Ordinal);
        Assert.Contains("First summary.", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CrawlAsync_IncludeMarkdown_DefaultSuppression_Removes_Repeated_Listing_Card_Metadata() {
        Dictionary<string, string> responses = new() {
            ["/"] = """
<html>
  <body>
    <main>
      <div class="blog-feed">
        <article class="post-card">
          <div class="post-date">15 June</div>
          <div class="post-time">21:52</div>
          <div class="entry-meta"><span class="post-meta-author">By Przemyslaw Klys</span></div>
          <div class="post-title"><h3><a href="/post-one" rel="bookmark">15 Jun: First post</a></h3></div>
          <div class="summary"><p>First summary.</p></div>
          <div class="post-read-more"><a href="/post-one">Read More</a></div>
        </article>
        <article class="post-card">
          <div class="post-date">14 June</div>
          <div class="post-time">19:20</div>
          <div class="entry-meta"><span class="post-meta-author">By Another Author</span></div>
          <div class="post-title"><h3><a href="/post-two" rel="bookmark">14 Jun: Second post</a></h3></div>
          <div class="summary"><p>Second summary.</p></div>
          <div class="post-read-more"><a href="/post-two">Read More</a></div>
        </article>
      </div>
    </main>
  </body>
</html>
"""
        };

        HttpListener server = StartServer(responses, out string rootUrl);
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(rootUrl, new HtmlCrawlOptions {
                MaxDepth = 0,
                MaxPages = 1,
                Selector = "main",
                IncludeMarkdown = true
            });

            HtmlCrawlPage page = Assert.Single(result.Pages);
            Assert.Equal(MarkdownHtmlListingCardMetadataMode.SuppressInRepeatedCards, result.ListingCardMetadataMode);
            Assert.DoesNotContain("15 June", page.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain("21:52", page.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain("By Przemyslaw Klys", page.Markdown, StringComparison.Ordinal);
            Assert.DoesNotContain("[Read More](", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("[15 Jun: First post](", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("First summary.", page.Markdown, StringComparison.Ordinal);
        } finally {
            DisposeListenerSafely(server);
        }
    }

    [Fact]
    public async Task CrawlAsync_IncludeMarkdown_CanPreserve_Repeated_Listing_Card_Metadata_WhenRequested() {
        Dictionary<string, string> responses = new() {
            ["/"] = """
<html>
  <body>
    <main>
      <div class="blog-feed">
        <article class="post-card">
          <div class="post-date">15 June</div>
          <div class="post-time">21:52</div>
          <div class="entry-meta"><span class="post-meta-author">By Przemyslaw Klys</span></div>
          <div class="post-title"><h3><a href="/post-one" rel="bookmark">15 Jun: First post</a></h3></div>
          <div class="summary"><p>First summary.</p></div>
          <div class="post-read-more"><a href="/post-one">Read More</a></div>
        </article>
        <article class="post-card">
          <div class="post-date">14 June</div>
          <div class="post-time">19:20</div>
          <div class="entry-meta"><span class="post-meta-author">By Another Author</span></div>
          <div class="post-title"><h3><a href="/post-two" rel="bookmark">14 Jun: Second post</a></h3></div>
          <div class="summary"><p>Second summary.</p></div>
          <div class="post-read-more"><a href="/post-two">Read More</a></div>
        </article>
      </div>
    </main>
  </body>
</html>
"""
        };

        HttpListener server = StartServer(responses, out string rootUrl);
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(rootUrl, new HtmlCrawlOptions {
                MaxDepth = 0,
                MaxPages = 1,
                Selector = "main",
                IncludeMarkdown = true,
                ListingCardMetadataMode = MarkdownHtmlListingCardMetadataMode.Preserve
            });

            HtmlCrawlPage page = Assert.Single(result.Pages);
            Assert.Equal(MarkdownHtmlListingCardMetadataMode.Preserve, result.ListingCardMetadataMode);
            Assert.Contains("15 June", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("21:52", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("By Przemyslaw Klys", page.Markdown, StringComparison.Ordinal);
            Assert.Contains("[Read More](", page.Markdown, StringComparison.Ordinal);
        } finally {
            DisposeListenerSafely(server);
        }
    }

    [Fact]
    public void ConvertToMarkdownDocument_UsesTypedOfficeImoAstForResponsiveImages() {
        const string html = """
<main>
  <figure>
    <picture>
      <source srcset="/img/hero.webp 1x, /img/hero@2x.webp 2x" type="image/webp" />
      <img alt="Hero" />
    </picture>
    <figcaption>Hero image</figcaption>
  </figure>
</main>
""";

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/docs/start");

        var image = Assert.IsType<ImageBlock>(Assert.Single(document.Blocks));
        Assert.Equal("https://example.com/img/hero.webp", image.Path);
        Assert.Equal("Hero", image.AltText);
        Assert.Equal("Hero image", image.Caption);
    }

    [Fact]
    public void ConvertToMarkdownDocument_PreservesLinkedFigureHtmlMetadataInTypedAst() {
        const string html = """
<main>
  <figure>
    <a href="/docs/hero" title="Hero page" target="_blank" rel="nofollow sponsored">
      <img src="/img/hero.png" alt="Hero" title="View hero" />
    </a>
    <figcaption>Hero image</figcaption>
  </figure>
</main>
""";

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/docs/start");

        var image = Assert.IsType<ImageBlock>(Assert.Single(document.Blocks));
        Assert.Equal("https://example.com/img/hero.png", image.Path);
        Assert.Equal("Hero", image.AltText);
        Assert.Equal("View hero", image.Title);
        Assert.Equal("https://example.com/docs/hero", image.Hyperlink);
        Assert.Equal("Hero page", image.LinkTitle);
        Assert.Equal("_blank", image.LinkTarget);
        Assert.Equal("nofollow sponsored", image.LinkRel);
        Assert.Equal("Hero image", image.Caption);

        string renderedHtml = document.ToHtml(new MarkdownHtmlExportOptions { DocumentOutput = { Shell = OfficeHtmlShell.Fragment, DefaultStyles = OfficeHtmlStyleDelivery.None }, Style = OfficeHtmlStyle.Plain, ArticleClass = null });
        Assert.Contains("<a href=\"https://example.com/docs/hero\" title=\"Hero page\" target=\"_blank\" rel=\"", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("nofollow", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("sponsored", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("noopener", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("noreferrer", renderedHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertToMarkdownDocument_PreservesInlineLinkHtmlMetadataInTypedAst() {
        const string html = """
<main>
  <p><a href="/docs/hero" title="Hero docs" target="_blank" rel="nofollow sponsored">Read more</a></p>
</main>
""";

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/docs/start");

        var paragraph = Assert.IsType<ParagraphBlock>(Assert.Single(document.Blocks));
        var link = Assert.IsType<LinkInline>(Assert.Single(paragraph.Inlines.Nodes));
        Assert.Equal("Read more", link.Text);
        Assert.Equal("https://example.com/docs/hero", link.Url);
        Assert.Equal("Hero docs", link.Title);
        Assert.Equal("_blank", link.LinkTarget);
        Assert.Equal("nofollow sponsored", link.LinkRel);

        string renderedHtml = document.ToHtml(new MarkdownHtmlExportOptions { DocumentOutput = { Shell = OfficeHtmlShell.Fragment, DefaultStyles = OfficeHtmlStyleDelivery.None }, Style = OfficeHtmlStyle.Plain, ArticleClass = null });
        Assert.Contains("<a href=\"https://example.com/docs/hero\" title=\"Hero docs\" target=\"_blank\" rel=\"", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("nofollow", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("sponsored", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("noopener", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("noreferrer", renderedHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertToMarkdownDocument_PreservesArtDirectedPictureSourcesInTypedAst() {
        string html = ReadFixture("publisher-art-direction-picture-article.html");

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/world/live/storm-update.html");

        Assert.Collection(document.Blocks,
            block => Assert.Equal("Storm Update", Assert.IsType<HeadingBlock>(block).Text),
            block => {
                var image = Assert.IsType<ImageBlock>(block);
                Assert.Equal("https://example.com/news/2026/media/storm-wide.webp", image.Path);
                Assert.Equal("https://example.com/news/2026/media/storm-fallback.jpg", image.PictureFallbackPath);
                Assert.Collection(image.PictureSources,
                    source => {
                        Assert.Equal("https://example.com/news/2026/media/storm-wide.webp", source.Path);
                        Assert.Equal("https://example.com/news/2026/media/storm-wide.webp 1x, https://example.com/news/2026/media/storm-wide@2x.webp 2x", source.SrcSet);
                        Assert.Equal("(min-width: 960px)", source.Media);
                        Assert.Equal("image/webp", source.Type);
                        Assert.Equal("100vw", source.Sizes);
                    },
                    source => {
                        Assert.Equal("https://example.com/news/2026/media/storm-mobile.webp", source.Path);
                        Assert.Equal("https://example.com/news/2026/media/storm-mobile.webp 1x, https://example.com/news/2026/media/storm-mobile@2x.webp 2x", source.SrcSet);
                        Assert.Equal("(max-width: 959px)", source.Media);
                        Assert.Equal("image/webp", source.Type);
                        Assert.Equal("100vw", source.Sizes);
                    });
            });

        string renderedHtml = document.ToHtml(new MarkdownHtmlExportOptions { DocumentOutput = { Shell = OfficeHtmlShell.Fragment, DefaultStyles = OfficeHtmlStyleDelivery.None }, Style = OfficeHtmlStyle.Plain, ArticleClass = null });
        Assert.Contains("<picture>", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("storm-fallback.jpg", renderedHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertToMarkdownDocument_PreservesCdnLazyPictureSourcesInTypedAst() {
        string html = ReadFixture("publisher-cdn-lazy-picture-article.html");

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/world/live/storm-update.html");

        Assert.Collection(document.Blocks,
            block => Assert.Equal("Storm Update", Assert.IsType<HeadingBlock>(block).Text),
            block => {
                var image = Assert.IsType<ImageBlock>(block);
                Assert.Equal("https://cdn.example.net/images/storm-wide.avif", image.Path);
                Assert.Equal("https://example.com/news/2026/media/storm-fallback.jpg", image.PictureFallbackPath);
                Assert.Collection(image.PictureSources,
                    source => {
                        Assert.Equal("https://cdn.example.net/images/storm-wide.avif", source.Path);
                        Assert.Equal("https://cdn.example.net/images/storm-wide.avif 1x, https://cdn.example.net/images/storm-wide@2x.avif 2x", source.SrcSet);
                        Assert.Equal("(min-width: 960px)", source.Media);
                        Assert.Equal("image/avif", source.Type);
                        Assert.Equal("100vw", source.Sizes);
                    },
                    source => {
                        Assert.Equal("https://example.com/news/2026/media/storm-mobile.webp", source.Path);
                        Assert.Equal("https://example.com/news/2026/media/storm-mobile.webp 1x, https://example.com/news/2026/media/storm-mobile@2x.webp 2x", source.SrcSet);
                        Assert.Equal("(max-width: 959px)", source.Media);
                        Assert.Equal("image/webp", source.Type);
                        Assert.Equal("100vw", source.Sizes);
                    });
            });

        string renderedHtml = document.ToHtml(new MarkdownHtmlExportOptions { DocumentOutput = { Shell = OfficeHtmlShell.Fragment, DefaultStyles = OfficeHtmlStyleDelivery.None }, Style = OfficeHtmlStyle.Plain, ArticleClass = null });
        Assert.Contains("https://cdn.example.net/images/storm-wide.avif", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("storm-fallback.jpg", renderedHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data:image/gif", renderedHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertToMarkdownDocument_PreservesWidthDescriptorPictureSourcesInTypedAst() {
        string html = ReadFixture("publisher-width-descriptor-picture-article.html");

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/world/live/storm-update.html");

        Assert.Collection(document.Blocks,
            block => Assert.Equal("Storm Update", Assert.IsType<HeadingBlock>(block).Text),
            block => {
                var image = Assert.IsType<ImageBlock>(block);
                Assert.Equal("https://example.com/news/2026/media/storm-wide.webp?fit=cover&crop=10,20,300,400", image.Path);
                Assert.Equal("https://example.com/news/2026/media/storm-fallback.jpg?download=1", image.PictureFallbackPath);
                Assert.Collection(image.PictureSources,
                    source => {
                        Assert.Equal("https://example.com/news/2026/media/storm-wide.webp?fit=cover&crop=10,20,300,400", source.Path);
                        Assert.Equal("https://example.com/news/2026/media/storm-wide.webp?fit=cover&crop=10,20,300,400 640w, https://example.com/news/2026/media/storm-wide.webp?fit=cover&crop=20,40,600,800 1280w", source.SrcSet);
                        Assert.Equal("(min-width: 960px)", source.Media);
                        Assert.Equal("image/webp", source.Type);
                        Assert.Equal("(min-width: 960px) 90vw, 100vw", source.Sizes);
                    },
                    source => {
                        Assert.Equal("https://example.com/news/2026/media/storm-mobile.webp?fit=cover&crop=5,10,200,250", source.Path);
                        Assert.Equal("https://example.com/news/2026/media/storm-mobile.webp?fit=cover&crop=5,10,200,250 320w, https://example.com/news/2026/media/storm-mobile.webp?fit=cover&crop=10,20,400,500 640w", source.SrcSet);
                        Assert.Equal("(max-width: 959px)", source.Media);
                        Assert.Equal("image/webp", source.Type);
                        Assert.Equal("100vw", source.Sizes);
                    });
            });

        string renderedHtml = document.ToHtml(new MarkdownHtmlExportOptions { DocumentOutput = { Shell = OfficeHtmlShell.Fragment, DefaultStyles = OfficeHtmlStyleDelivery.None }, Style = OfficeHtmlStyle.Plain, ArticleClass = null });
        Assert.Contains("<source srcset=\"https://example.com/news/2026/media/storm-wide.webp?fit=cover&amp;crop=10,20,300,400 640w, https://example.com/news/2026/media/storm-wide.webp?fit=cover&amp;crop=20,40,600,800 1280w\" media=\"(min-width: 960px)\" type=\"image/webp\" sizes=\"(min-width: 960px) 90vw, 100vw\" />", renderedHtml, StringComparison.Ordinal);
        Assert.Contains("<source srcset=\"https://example.com/news/2026/media/storm-mobile.webp?fit=cover&amp;crop=5,10,200,250 320w, https://example.com/news/2026/media/storm-mobile.webp?fit=cover&amp;crop=10,20,400,500 640w\" media=\"(max-width: 959px)\" type=\"image/webp\" sizes=\"100vw\" />", renderedHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("%20", renderedHtml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("publisher-linked-picture-article.html", "publisher-linked-picture-article.html.snapshot.txt")]
    [InlineData("publisher-noscript-linked-picture-article.html", "publisher-noscript-linked-picture-article.html.snapshot.txt")]
    [InlineData("publisher-art-direction-picture-article.html", "publisher-art-direction-picture-article.html.snapshot.txt")]
    [InlineData("publisher-width-descriptor-picture-article.html", "publisher-width-descriptor-picture-article.html.snapshot.txt")]
    public void ConvertToMarkdownDocument_RendersPublisherFigureFixtureToStableHtmlSnapshot(string fixtureFileName, string snapshotFileName) {
        AssertRenderedHtmlSnapshot(fixtureFileName, snapshotFileName);
    }

    [Fact]
    public void ConvertToMarkdownDocument_UsesDocumentBaseHrefForRelativeResources() {
        const string html = """
<html>
  <head><base href="/static/docs/" /></head>
  <body>
    <main>
      <p><a href="guide/start">Docs</a></p>
      <figure><img src="img/hero.png" alt="Hero" /></figure>
    </main>
  </body>
</html>
""";

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/app/page.html");

        var paragraph = Assert.IsType<ParagraphBlock>(document.Blocks[0]);
        string markdown = document.ToMarkdown();
        Assert.Contains("[Docs](https://example.com/static/docs/guide/start)", markdown, StringComparison.Ordinal);

        var image = Assert.IsType<ImageBlock>(document.Blocks[1]);
        Assert.Equal("https://example.com/static/docs/img/hero.png", image.Path);
        Assert.Equal("Hero", image.AltText);
    }

    [Fact]
    public void ConvertToMarkdownDocument_HandlesMalformedFigureMarkupWithoutThrowing() {
        const string html = """
<main>
  <figure>
    <picture>
      <source srcset="/img/hero.webp 1x, /img/hero@2x.webp 2x"
      <img src="/img/hero-fallback.png" alt="Hero"
    </picture>
    <figcaption>Hero image
  </figure>
</main>
""";

        using MarkdownDocument document = HtmlMarkdownConverterAdapter.ConvertToMarkdownDocument(html, "https://example.com/docs/start");

        var image = Assert.IsType<ImageBlock>(Assert.Single(document.Blocks));
        Assert.Equal("https://example.com/img/hero.webp", image.Path);
        Assert.Contains("https://example.com/img/hero.webp", document.ToMarkdown(), StringComparison.Ordinal);
    }
}
