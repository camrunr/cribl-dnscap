using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace DnsCap.Tests;

public class ProcessCaptureTests
{
    [Fact]
    public async Task RunsCaptureProcessAndQueuesRealFixture()
    {
        if (OperatingSystem.IsWindows()) return;
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-process-{Guid.NewGuid()}.db");
        var script = Path.Combine(Path.GetTempPath(), $"dnscap-process-{Guid.NewGuid()}.sh");
        try
        {
            await File.WriteAllTextAsync(script, "#!/bin/sh\n/usr/bin/printf 'diagnostic line\\n' >&2\n/bin/cat '" + fixture.Replace("'", "'\\''") + "'\n");
            var options = new CollectorOptions("/bin/sh", "nic", "172.31.19.60", path, 1024 * 1024,
                "sensor", null, null, null, null);
            var worker = new Worker(options, NullLogger<Worker>.Instance);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            // An actual shell process is used; only its stdout data feeds the capture reader.
            var task = worker.RunCaptureOnceAsync(script, cts.Token);
            await task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var queue = new EventQueue(path, 1024 * 1024);
            var events = await queue.PeekAsync(10, 8192);
            Assert.Equal(2, events.Count);
            Assert.Equal(1, JsonDocument.Parse(events[0].Json).RootElement.GetProperty("activity_id").GetInt32());
        }
        finally
        {
            File.Delete(script);
            foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file);
        }
    }
}
