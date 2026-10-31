using DnsCap;
using System.Net;
using System.Text.Json;

namespace DnsCap.Tests;

public class SendTimeTests
{
    [Fact]
    public async Task AddsEpochSecondsTimeAtSendWithoutChangingQueuedCaptureTime()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-sendtime-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            var original = "{\"_time\":1234.25,\"kind\":\"query\"}";
            await queue.EnqueueAsync(original);
            string? seen = null;
            using var http = new HttpClient(new Handler(async request =>
            {
                seen = await request.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }));
            var sender = new HttpBatchSender(http, new Uri("https://example.test/cribl/_bulk"), "Bearer placeholder", () => DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
            Assert.False(await sender.FlushAsync(queue, 10, 4096));
            using var sent = JsonDocument.Parse(seen!.Trim());
            Assert.True(sent.RootElement.TryGetProperty("_time", out var time));
            Assert.Equal(1_800_000_000L, time.GetInt64());
            Assert.Equal(1234.25, sent.RootElement.GetProperty("capture_time").GetDouble());
            Assert.Equal(original, (await queue.PeekAsync(10, 4096)).Single().Json);
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => reply(request);
    }
}
