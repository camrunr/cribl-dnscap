using DnsCap;
using System.Net;
using System.Text.Json;

namespace DnsCap.Tests;

public class OcsfWirePayloadTests
{
    [Fact]
    public async Task WireEventUsesOnlyOcsfFieldsWithMillisecondTransmitTime()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-ocsf-wire-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            var observed = new DnsEvent(1, Guid.NewGuid(), 1_700_000_000.125, "sensor", "session", "nic", "client",
                "query", "192.0.2.10", "192.0.2.53", 55000, 53, "udp", "42",
                [new DnsQuestion("example.test", 1, 1)], [], null);
            await queue.EnqueueAsync(OcsfDnsActivity.Map(observed).ToJsonString());
            using var http = new HttpClient(new Handler());
            var sender = new HttpBatchSender(http, new Uri("https://example.test/cribl/_bulk"), "Bearer dummy",
                () => DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
            Assert.True(await sender.FlushAsync(queue, 1, 4096));
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class Handler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var doc = JsonDocument.Parse((await request.Content!.ReadAsStringAsync(ct)).Trim());
            Assert.False(doc.RootElement.TryGetProperty("_time", out _));
            Assert.Equal(1_700_000_000_125L, doc.RootElement.GetProperty("time").GetInt64());
            Assert.Equal(1_800_000_000_000L, doc.RootElement.GetProperty("metadata").GetProperty("transmit_time").GetInt64());
            return new(HttpStatusCode.OK);
        }
    }
}
