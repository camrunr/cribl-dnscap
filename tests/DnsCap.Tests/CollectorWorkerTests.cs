using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace DnsCap.Tests;

public class CollectorWorkerTests
{
    [Fact]
    public async Task ReplaysRealEkFixtureIntoDurableQueueWithoutCredentials()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-worker-{Guid.NewGuid()}.db");
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        try
        {
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1024 * 1024,
                "sensor", fixture, null, null, null);
            var worker = new Worker(options, NullLogger<Worker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
            await worker.StopAsync(CancellationToken.None);
            await using var queue = new EventQueue(path, 1024 * 1024);
            var batch = await queue.PeekAsync(10, 8192);
            Assert.Equal(2, batch.Count);
            var kinds = batch.Select(x => JsonDocument.Parse(x.Json).RootElement.GetProperty("activity_id").GetInt32()).ToArray();
            Assert.Equal([1, 2], kinds);
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    [Fact]
    public void RejectsDeliveryEndpointWithoutTokenBeforeStartingCapture()
    {
        Assert.Throws<ArgumentException>(() => new CollectorOptions("tshark", "nic", "172.31.19.60",
            "queue.db", 1024, "sensor", null, "https://example.test:20000", null, null).Validate());
    }
}
