using System.Text;
using System.Linq;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HtmlTinkerX.Tests;

public class HtmlUtilitiesHttpTests {
    [Fact]
    public async Task ReadResponseContent_RejectsDeclaredContentLengthBeforeReading() {
        using HttpResponseMessage response = new(HttpStatusCode.OK) {
            Content = new ByteArrayContent(new byte[11])
        };

        InvalidDataException exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            HtmlUtilities.ReadResponseContentWithProperEncodingAsync(
                response,
                new HtmlHttpFetchOptions { MaximumResponseBytes = 10 }));

        Assert.Contains("10-byte limit", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadResponseContent_EnforcesLimitWhileStreamingUnknownLength() {
        using HttpResponseMessage response = new(HttpStatusCode.OK) {
            Content = new StreamContent(new UnknownLengthReadStream(new byte[11]))
        };

        Assert.Null(response.Content.Headers.ContentLength);

        InvalidDataException exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            HtmlUtilities.ReadResponseContentWithProperEncodingAsync(
                response,
                new HtmlHttpFetchOptions { MaximumResponseBytes = 10 }));

        Assert.Contains("supplied 11 bytes", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("text/html; charset=iso-8859-1", new byte[] { 0x61, 0x92, 0x80 }, "a\u2019\u20ac")]
    [InlineData("text/html; charset=iso-8859-2", new byte[] { 0xb1, 0xe6 }, "\u0105\u0107")]
    [InlineData("text/html; charset=windows-1250", new byte[] { 0xb9, 0xe6 }, "\u0105\u0107")]
    [InlineData("text/html; charset=no-such-charset", new byte[] { 0xc5, 0xbc }, "\u017c")]
    public async Task ReadResponseContent_ReadsCharsetsLikeABrowser(string contentType, byte[] body, string expected) {
        using HttpResponseMessage response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        response.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);

        Assert.Equal(expected, await HtmlUtilities.ReadResponseContentWithProperEncodingAsync(response));
    }

    [Theory]
    [InlineData("utf-16", new byte[] { 0xc5, 0xbc }, "\u017c")]
    [InlineData("windows-1250", new byte[] { 0xb9 }, "\u0105")]
    public async Task ReadResponseContent_UsesTheDeclarationInThePage(string charset, byte[] text, string expected) {
        string declaration = $"<!--{new string('x', 3000)}--><meta charset={charset}>";
        using HttpResponseMessage response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes(declaration).Concat(text).ToArray()) };

        Assert.Equal(declaration + expected, await HtmlUtilities.ReadResponseContentWithProperEncodingAsync(response));
    }

    [Fact]
    public async Task ReadResponseContent_ReadsACharsetLabelAcrossTheSearchLimit() {
        const string start = "<!---->\n<meta charset=\"iso-8859-1";
        string page = "<!--" + new string('x', 65536 - start.Length) + start.Substring(4) + "5\">";
        using HttpResponseMessage response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes(page).Append((byte)0xA4).ToArray()) };

        Assert.Equal(page + "\u20ac", await HtmlUtilities.ReadResponseContentWithProperEncodingAsync(response));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(200000)]
    public async Task ReadResponseBytes_ReturnsTheCompleteBodyUpToTheLimit(int length) {
        byte[] body = Enumerable.Range(0, length).Select(static value => (byte)value).ToArray();
        using HttpResponseMessage response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

        Assert.Equal(body, await HtmlUtilities.ReadResponseBytesAsync(response, Math.Max(length, 1)));
        if (length > 1) {
            using HttpResponseMessage larger = new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            await Assert.ThrowsAsync<InvalidDataException>(() => HtmlUtilities.ReadResponseBytesAsync(larger, length - 1));
        }
    }

    [Fact]
    public async Task ReadResponseContent_CancelsDuringBodyRead() {
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(100));
        using HttpResponseMessage response = new(HttpStatusCode.OK) {
            Content = new StreamContent(new BlockingReadStream())
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HtmlUtilities.ReadResponseContentWithProperEncodingAsync(
                response,
                new HtmlHttpFetchOptions { MaximumResponseBytes = 10 },
                cancellation.Token));
    }

    [Fact]
    public async Task LegacyReadResponseContent_UsesDefaultLimitAndAllowsAnExplicitLargerLimit() {
        using ByteArrayContent content = new(System.Text.Encoding.UTF8.GetBytes("ok"));
        content.Headers.ContentLength = HtmlHttpFetchOptions.DefaultMaximumResponseBytes + 1L;
        using HttpResponseMessage response = new(HttpStatusCode.OK) { Content = content };

        await Assert.ThrowsAsync<InvalidDataException>(() => HtmlUtilities.ReadResponseContentWithProperEncodingAsync(response, CancellationToken.None));
        string result = await HtmlUtilities.ReadResponseContentWithProperEncodingAsync(response, new HtmlHttpFetchOptions { MaximumResponseBytes = HtmlHttpFetchOptions.DefaultMaximumResponseBytes + 1 });
        Assert.Equal("ok", result);
    }

    [Fact]
    public async Task GetStringWithProperEncoding_UsesCallerLimitAndCancellationContract() {
        using HttpClient client = new(new ResponseHandler(new byte[11]));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            HtmlUtilities.GetStringWithProperEncodingAsync(
                client,
                "https://example.test/large",
                new HtmlHttpFetchOptions { MaximumResponseBytes = 10 }));
    }

    [Fact]
    public async Task GetStringWithProperEncoding_AppliesHttpClientTimeoutDuringBodyRead() {
        using HttpClient client = new(new StreamingResponseHandler()) {
            Timeout = TimeSpan.FromMilliseconds(100)
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HtmlUtilities.GetStringWithProperEncodingAsync(client, "https://example.test/slow-body"));
    }

    [Fact]
    public async Task PublicUrlParser_ForwardsCallerFetchLimit() {
        using HttpClient client = new(new ResponseHandler(new byte[11]));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            HtmlParser.ParseUrlMetaTagsAsync(
                "https://example.test/large",
                client,
                new HtmlHttpFetchOptions { MaximumResponseBytes = 10 }));
    }

    private sealed class ResponseHandler : HttpMessageHandler {
        private readonly byte[] _content;

        public ResponseHandler(byte[] content) => _content = content;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new ByteArrayContent(_content),
                RequestMessage = request
            });
    }

    private sealed class StreamingResponseHandler : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StreamContent(new BlockingReadStream()),
                RequestMessage = request
            });
    }

    private sealed class BlockingReadStream : Stream {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return 0;
        }
    }
}
