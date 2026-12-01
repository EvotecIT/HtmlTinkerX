using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace HtmlTinkerX.Tests;

public partial class HtmlCrawlerTests {
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CrawlAsync_ResumeAccountsForInterruptedCanonicalDownload(int resumeConcurrency) {
        var duplicateStarted = CrawlSignal();
        var releaseDuplicate = CrawlSignal();
        int duplicateRequests = 0;
        int unusedRequests = 0;
        await using ConcurrentCrawlServer server = new(async (context, token) => {
            switch (context.Request.Url!.AbsolutePath) {
                case "/": await RespondAsync(context, "<a href='/one'>One</a><a href='/two'>Two</a>"); break;
                case "/one":
                    await AwaitCrawlSignalAsync(duplicateStarted.Task, token);
                    await RespondAsync(context, "<link rel='canonical' href='/two'><main>Canonical page</main>");
                    break;
                case "/two":
                    if (Interlocked.Increment(ref duplicateRequests) == 1) {
                        duplicateStarted.TrySetResult(true);
                        await SendHeldCrawlBodyAsync(context, "<main>Duplicate</main>", releaseDuplicate.Task, token);
                    } else await RespondAsync(context, "<main>Duplicate</main>");
                    break;
                default:
                    Interlocked.Increment(ref unusedRequests);
                    await RespondAsync(context, "<main>Pending page</main>");
                    break;
            }
        });
        string output = Path.Combine(Path.GetTempPath(), "HtmlCrawlerCanonicalResume", Guid.NewGuid().ToString("N"));
        using CancellationTokenSource cancellation = new();
        HtmlCrawlOptions options = ConcurrentOptions(3, 2);
        options.UseCanonicalUrls = true;
        options.Timeout = 5000;
        options.OutputPath = output;
        options.MaxDepth = 2;
        options.PageHandler = (page, _) => {
            if (page.Depth == 1) page.Follow("/unused", priority: 10);
            return Task.CompletedTask;
        };
        Task<HtmlCrawlResult> crawling = HtmlCrawler.CrawlAsync(server.Url, options, cancellation.Token);
        try {
            using CancellationTokenSource checkpointDeadline = new(5000);
            while (true) {
                try {
                    if ((await HtmlCrawler.LoadResultAsync(output, checkpointDeadline.Token)).Pages.Count == 2) break;
                } catch (IOException) { }
                await Task.Delay(10, checkpointDeadline.Token);
            }

            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => crawling);

            HtmlCrawlOptions resume = options.Clone();
            resume.ResumePath = output;
            resume.MaxConcurrentPageRequests = resumeConcurrency;
            HtmlCrawlResult resumed = await HtmlCrawler.CrawlAsync(server.Url, resume);

            Assert.Equal(2, Volatile.Read(ref duplicateRequests));
            Assert.Equal(0, Volatile.Read(ref unusedRequests));
            Assert.Equal(HtmlCrawlSkipReason.Duplicate, Assert.Single(resumed.SkippedPages).SkipReason);
            Assert.Contains(resumed.PendingPages, page => page.Url == server.Url + "unused" && page.Priority == 10);
        } finally {
            cancellation.Cancel();
            releaseDuplicate.TrySetResult(true);
            try { await crawling; } catch (OperationCanceledException) { }
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task CrawlAsync_ResumeSkipsCanonicalAliasThatWasNeverPrefetched() {
        int aliasRequests = 0;
        await using ConcurrentCrawlServer server = new(async (context, token) => {
            switch (context.Request.Url!.AbsolutePath) {
                case "/": await RespondAsync(context, "<a href='/one'>One</a><a href='/two'>Two</a><a href='/remaining'>Remaining</a>"); break;
                case "/one": await RespondAsync(context, "<link rel='canonical' href='/two'><main>Canonical page</main>"); break;
                case "/two":
                    Interlocked.Increment(ref aliasRequests);
                    await RespondAsync(context, "<main>Alias</main>");
                    break;
                default: await RespondAsync(context, "<main>Remaining page</main>"); break;
            }
        });
        string output = Path.Combine(Path.GetTempPath(), "HtmlCrawlerUnstartedAlias", Guid.NewGuid().ToString("N"));
        HtmlCrawlOptions options = ConcurrentOptions(2, 2);
        options.UseCanonicalUrls = true;
        options.OutputPath = output;
        try {
            HtmlCrawlResult first = await HtmlCrawler.CrawlAsync(server.Url, options);
            Assert.Contains(first.PendingPages, page => page.Url == server.Url + "two");

            HtmlCrawlOptions resume = options.Clone();
            resume.ResumePath = output;
            resume.MaxPages = 3;
            HtmlCrawlResult resumed = await HtmlCrawler.CrawlAsync(server.Url, resume);

            Assert.Equal(0, Volatile.Read(ref aliasRequests));
            Assert.Equal(3, resumed.Pages.Count);
            Assert.EndsWith("/remaining", resumed.Pages[2].Url);
        } finally {
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CrawlAsync_ConcurrentDownloadsRejectReusableResponseCaches(bool storeResponses) {
        HtmlCrawlOptions options = ConcurrentOptions(3, 2);
        if (storeResponses) options.CacheResponses = true;
        else options.RefreshPath = Path.Combine(Path.GetTempPath(), "unused-refresh-" + Guid.NewGuid().ToString("N"));

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => HtmlCrawler.CrawlAsync("https://example.test/", options));

        Assert.Equal(nameof(HtmlCrawlOptions.MaxConcurrentPageRequests), error.ParamName);
        Assert.Contains("ordered cookie state", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(503)]
    public async Task CrawlAsync_ConcurrentDownloadsPreserveFailedDuplicateAccountingOnResume(int status) {
        var bothEntered = CrawlSignal();
        int children = 0;
        int unusedRequests = 0;
        await using ConcurrentCrawlServer server = new(async (context, token) => {
            string path = context.Request.Url!.AbsolutePath;
            if (path == "/") await RespondAsync(context, "<a href='/one'>One</a><a href='/two'>Two</a><a href='/unused'>Unused</a>");
            else if (path == "/unused") { Interlocked.Increment(ref unusedRequests); await RespondAsync(context, "unused"); }
            else {
                if (Interlocked.Increment(ref children) == 2) bothEntered.TrySetResult(true);
                await AwaitCrawlSignalAsync(bothEntered.Task, token);
                if (path == "/one") await RespondAsync(context, "<link rel='canonical' href='/two'><main>Canonical page</main>");
                else if (status == 0) await Task.Delay(Timeout.Infinite, token);
                else { context.Response.StatusCode = status; context.Response.ContentLength64 = 0; }
            }
        });
        HtmlCrawlOptions options = ConcurrentOptions(3, 2);
        options.UseCanonicalUrls = true;
        options.Timeout = 1000;
        string output = Path.Combine(Path.GetTempPath(), "HtmlCrawlerConcurrencyFailedResume", Guid.NewGuid().ToString("N"));
        try {
            HtmlCrawlResult result = await HtmlCrawler.CrawlAsync(server.Url, options);
            HtmlCrawlPage failed = Assert.Single(result.Pages, page => page.Status == HtmlCrawlPageStatus.Failed);
            Assert.Equal(status == 0 ? (int?)null : status, failed.StatusCode);
            Assert.Equal(3, result.Pages.Count);
            await HtmlCrawler.SaveResultAsync(result, output);
            HtmlCrawlOptions resume = options.Clone();
            resume.ResumePath = output;
            HtmlCrawlResult resumed = await HtmlCrawler.CrawlAsync(server.Url, resume);
            Assert.Equal(3, resumed.Pages.Count);
            Assert.Single(resumed.Pages, page => page.Status == HtmlCrawlPageStatus.Failed);
            Assert.Equal(0, Volatile.Read(ref unusedRequests));
        } finally {
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task CrawlAsync_ConcurrentDownloadsCancelWhileRedirectRobotsHoldsTheGate() {
        var robotsEntered = CrawlSignal();
        var releaseRobots = CrawlSignal();
        await using ConcurrentCrawlServer destination = new(async (context, token) => {
            if (context.Request.Url!.AbsolutePath == "/robots.txt") {
                robotsEntered.TrySetResult(true);
                await SendHeldCrawlBodyAsync(context, "User-agent: *\nAllow: /", releaseRobots.Task, token);
            } else await RespondAsync(context, "<main>Redirected page</main>");
        });
        await using ConcurrentCrawlServer origin = new(async (context, token) => {
            switch (context.Request.Url!.AbsolutePath) {
                case "/robots.txt": await RespondAsync(context, "User-agent: *\nAllow: /"); break;
                case "/": await RespondAsync(context, "<a href='/one'>One</a><a href='/two'>Two</a>"); break;
                case "/one":
                    context.Response.StatusCode = 302;
                    context.Response.RedirectLocation = destination.Url + "page";
                    context.Response.ContentLength64 = 0;
                    break;
                default: await RespondAsync(context, "<main>Other page</main>"); break;
            }
        });
        HtmlCrawlOptions options = ConcurrentOptions(3, 2);
        options.RespectRobotsTxt = true;
        using CancellationTokenSource cancellation = new();
        Task<HtmlCrawlResult> crawling = HtmlCrawler.CrawlAsync(origin.Url, options, cancellation.Token);
        try {
            // The destination robots body holds the same gate used by coordinator checks.
            await AwaitCrawlSignalAsync(robotsEntered.Task);
            cancellation.Cancel();
            Assert.Same(crawling, await Task.WhenAny(crawling, Task.Delay(5000)));
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => crawling);
            Assert.Equal(cancellation.Token, error.CancellationToken);
        } finally { releaseRobots.TrySetResult(true); }
    }
}
