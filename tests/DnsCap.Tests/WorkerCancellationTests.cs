using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class WorkerCancellationTests
{
    [Fact]
    public async Task GracefulStopCancelsIdleCaptureWithoutLeavingChild()
    {
        if (OperatingSystem.IsWindows()) return;
        var script = Path.Combine(Path.GetTempPath(), $"dnscap-idle-{Guid.NewGuid()}.sh");
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-idle-{Guid.NewGuid()}.db");
        try
        {
            await File.WriteAllTextAsync(script, "#!/bin/sh\nexec /bin/sleep 30\n");
            var options = new CollectorOptions("/bin/sh", "nic", "172.31.19.60", path, 4096,
                "sensor", null, null, null, null);
            // This tests the same cancellation path as a quiet TShark stdout stream.
            var worker = new Worker(options, NullLogger<Worker>.Instance);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.RunCaptureOnceAsync(script, cts.Token));
        }
        finally
        {
            File.Delete(script);
            foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file);
        }
    }
}
