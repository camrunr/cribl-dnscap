using DnsCap;
using System.Net;
using System.Text.Json;

namespace DnsCap.Tests;

public class SendTimeRetryTests
{
    [Fact]
    public async Task RetriesRestampSendTimeAndKeepOriginalCaptureTime()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-send-retry-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"_time\":1000.125,\"kind\":\"query\"}");
            var observed = new List<string>();
            using var http = new HttpClient(new Handler(async request =>
            {
                observed.Add(await request.Content!.ReadAsStringAsync());
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }));
            long now = 1_800_000_000;
            var sender = new HttpBatchSender(http, new Uri("https://example.test/cribl/_bulk"), "Bearer placeholder",
                () => DateTimeOffset.FromUnixTimeSeconds(now));
            Assert.False(await sender.FlushAsync(queue, 10, 4096));
            now = 1_800_000_010;
            Assert.False(await sender.FlushAsync(queue, 10, 4096));
            Assert.Equal(2, observed.Count);
            Assert.Equal(1_800_000_000, JsonDocument.Parse(observed[0].Trim()).RootElement.GetProperty("_time").GetInt64());
            var retried = JsonDocument.Parse(observed[1].Trim()).RootElement;
            Assert.Equal(1_800_000_010, retried.GetProperty("_time").GetInt64());
            Assert.Equal(1000.125, retried.GetProperty("capture_time").GetDouble());
            Assert.Equal(1, await queue.CountAsync());
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => reply(request);
    }
}
