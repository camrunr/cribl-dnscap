using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class ReplayExitTests
{
    [Fact]
    public async Task ReplayModeFinishesHostWithoutWaitingForManualStop()
    {
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-replay-exit-{Guid.NewGuid()}.db");
        try
        {
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1024 * 1024,
                "sensor", fixture, null, null, null);
            var worker = new Worker(options, NullLogger<Worker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(worker.ReplayCompleted);
            await worker.StopAsync(CancellationToken.None);
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }
}
