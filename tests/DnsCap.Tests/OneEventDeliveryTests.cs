using DnsCap;
using System.Net;
using System.Text.Json;

namespace DnsCap.Tests;

public class OneEventDeliveryTests
{
    [Fact]
    public async Task SendsOneRealDnsObservationWithSendTimestamp()
    {
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-one-{Guid.NewGuid()}.db");
        try
        {
            using (var reader = File.OpenText(fixture))
            await using (var queue = new EventQueue(path, 4096))
            {
                await foreach (var evt in EkStreamReader.ReadAsync(reader, "sensor", "session", "nic", "172.31.19.60"))
                {
                    await queue.EnqueueAsync(JsonSerializer.Serialize(evt));
                    break;
                }
            }
            await using var reopened = new EventQueue(path, 4096);
            string? payload = null;
            using var http = new HttpClient(new Handler(async request =>
            {
                payload = await request.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("{\"message\":\"success\",\"count\":1}") };
            }));
            var sender = new HttpBatchSender(http, new Uri("https://example.test/cribl/_bulk"), "Bearer placeholder",
                () => DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
            Assert.True(await sender.FlushAsync(reopened, 1, 4096));
            using var parsed = JsonDocument.Parse(payload!.Trim());
            Assert.Equal("dns.collector.test", parsed.RootElement.GetProperty("questions")[0].GetProperty("Name").GetString());
            Assert.Equal(1_800_000_000L, parsed.RootElement.GetProperty("_time").GetInt64());
            Assert.True(parsed.RootElement.TryGetProperty("capture_time", out _));
            Assert.Equal(0, await reopened.CountAsync());
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => reply(request);
    }
}
