using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace DnsCap.Tests;

public class OcsfWorkerPayloadTests
{
    [Fact]
    public async Task ReplayQueuesOcsfEventsNotLegacyFields()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-ocsf-worker-{Guid.NewGuid()}.db");
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        try
        {
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1_000_000,
                "sensor", fixture, null, null, null);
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
                Assert.Equal(4003, doc.RootElement.GetProperty("class_uid").GetInt32());
                Assert.Equal("1.8.0", doc.RootElement.GetProperty("metadata").GetProperty("version").GetString());
                Assert.False(doc.RootElement.TryGetProperty("schema_version", out _));
                Assert.False(doc.RootElement.TryGetProperty("questions", out _));
            }
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }
}
