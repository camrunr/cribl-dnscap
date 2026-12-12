using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace DnsCap.Tests;

public class RawWorkerPayloadTests
{
    [Fact]
    public async Task ReplayQueuesOneRawTextLinePerEventWhenConfigured()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-raw-worker-{Guid.NewGuid()}.db");
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        try
        {
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1_000_000,
                "sensor", fixture, null, null, null) { OutputFormat = "raw" };
            var worker = new Worker(options, NullLogger<Worker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
            await worker.StopAsync(CancellationToken.None);
            await using var queue = new EventQueue(path, 1_000_000);
            var rows = await queue.PeekAsync(10, 100_000);
            Assert.Equal(2, rows.Count);
            foreach (var row in rows)
            {
                using var doc = JsonDocument.Parse(row.Json);
                Assert.False(doc.RootElement.TryGetProperty("class_uid", out _));
                Assert.True(doc.RootElement.GetProperty("_time").GetDouble() > 0);
                Assert.Equal("sensor", doc.RootElement.GetProperty("sensor_id").GetString());
                Assert.Equal("nic", doc.RootElement.GetProperty("capture_interface").GetString());
                Assert.Equal("replay", doc.RootElement.GetProperty("capture_session_id").GetString());
                var raw = doc.RootElement.GetProperty("_raw").GetString();
                Assert.NotNull(raw);
                Assert.DoesNotContain('\n', raw);
                Assert.Contains("dns.collector.test IN A", raw);
            }
            Assert.Contains(rows, row => JsonDocument.Parse(row.Json).RootElement.GetProperty("_raw").GetString()!.Contains(" query "));
            Assert.Contains(rows, row => JsonDocument.Parse(row.Json).RootElement.GetProperty("_raw").GetString()!.Contains(" response "));
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    [Fact]
    public void UnknownOutputFormatIsRejected()
    {
        var options = new CollectorOptions("tshark", "nic", "172.31.19.60", "events.db", 4096,
            "sensor", "replay.ndjson", null, null, null) { OutputFormat = "xml" };
        Assert.Throws<ArgumentException>(() => options.Validate());
    }
}
