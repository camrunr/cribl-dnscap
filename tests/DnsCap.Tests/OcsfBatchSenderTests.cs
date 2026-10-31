using DnsCap;

namespace DnsCap.Tests;

public class OcsfBatchSenderTests
{
    [Fact]
    public async Task PreservesOcsfTimeAndAddsSendTimeToMetadata()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-ocsf-sender-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"class_uid\":4003,\"time\":1700000000123,\"metadata\":{\"version\":\"1.8.0\",\"product\":{\"name\":\"DnsCap\"}}}");
            using var client = new HttpClient(new Handler());
            var sender = new HttpBatchSender(client, new Uri("https://example.test/cribl/_bulk"), "Bearer dummy",
                () => DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
            Assert.True(await sender.FlushAsync(queue, 1, 4096));
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class Handler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var line = (await request.Content!.ReadAsStringAsync(ct)).Trim();
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            Assert.Equal(1_700_000_000_123L, doc.RootElement.GetProperty("time").GetInt64());
            Assert.Equal(1_800_000_000_000L, doc.RootElement.GetProperty("metadata").GetProperty("transmit_time").GetInt64());
            Assert.False(doc.RootElement.TryGetProperty("_time", out _));
            Assert.False(doc.RootElement.TryGetProperty("capture_time", out _));
            return new(System.Net.HttpStatusCode.OK);
        }
    }
}
