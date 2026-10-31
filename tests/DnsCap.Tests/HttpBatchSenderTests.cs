using DnsCap;
using System.Net;
using System.Text;
using System.Text.Json;

namespace DnsCap.Tests;

public class HttpBatchSenderTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(response(request));
    }

    [Fact]
    public async Task SendsNdjsonAndLeavesQueueOnFailure()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"a\":1}");
            await queue.EnqueueAsync("{\"a\":2}");
            var seen = "";
            using var http = new HttpClient(new StubHandler(req =>
            {
                seen = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert.Equal("Bearer sample", req.Headers.Authorization?.ToString());
                Assert.Equal("/cribl/_bulk", req.RequestUri?.AbsolutePath);
                Assert.Equal("application/ndjson", req.Content!.Headers.ContentType?.MediaType);
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }));
            var sender = new HttpBatchSender(http, new Uri("https://example.test/cribl/_bulk"), "Bearer sample");
            Assert.False(await sender.FlushAsync(queue, 10, 4096));
            var lines = seen.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.EndsWith("\n", seen);
            Assert.DoesNotContain("\r", seen);
            Assert.All(lines, line =>
            {
                using var parsed = JsonDocument.Parse(line);
                Assert.Equal(JsonValueKind.Object, parsed.RootElement.ValueKind);
                Assert.True(parsed.RootElement.GetProperty("_time").GetInt64() > 0);
            });
            Assert.Equal(2, (await queue.PeekAsync(10, 4096)).Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AcknowledgesOnlyVerifiedSuccessCount()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"a\":1}");
            using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"message\":\"success\",\"count\":1}")
            }));
            var sender = new HttpBatchSender(http, new Uri("https://example.test/cribl/_bulk"), "Bearer sample");
            Assert.True(await sender.FlushAsync(queue, 10, 4096));
            Assert.Empty(await queue.PeekAsync(10, 4096));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Acknowledges200EvenWhenBodyIsEmpty()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"a\":1}");
            using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
            var sender = new HttpBatchSender(http, new Uri("https://example.test/cribl/_bulk"), "Bearer sample");
            Assert.True(await sender.FlushAsync(queue, 10, 4096));
            Assert.Empty(await queue.PeekAsync(10, 4096));
        }
        finally { File.Delete(path); }
    }
}
