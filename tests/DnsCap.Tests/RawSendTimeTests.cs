using DnsCap;
using System.Net;
using System.Text.Json;

namespace DnsCap.Tests;

public class RawSendTimeTests
{
    [Fact]
    public async Task RawWrapperKeepsEventTimeInTimeAndStampsTransmitTimeAtSend()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-raw-sendtime-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            var original = "{\"_time\":1234.251,\"sensor_id\":\"sensor\",\"_raw\":\"line\"}";
            await queue.EnqueueAsync(original);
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
            foreach (var (payload, transmit) in new[] { (observed[0], 1_800_000_000_000L), (observed[1], 1_800_000_010_000L) })
            {
                using var sent = JsonDocument.Parse(payload.Trim());
                Assert.Equal(1234.251, sent.RootElement.GetProperty("_time").GetDouble());
                Assert.Equal(transmit, sent.RootElement.GetProperty("transmit_time").GetInt64());
                Assert.False(sent.RootElement.TryGetProperty("capture_time", out _));
            }
            Assert.Equal(original, (await queue.PeekAsync(10, 4096)).Single().Json);
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => reply(request);
    }
}
