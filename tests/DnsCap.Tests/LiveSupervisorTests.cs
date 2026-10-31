using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;

namespace DnsCap.Tests;

public class LiveSupervisorTests
{
    [Fact]
    public async Task CancellingLiveWorkerTerminatesCaptureChild()
    {
        if (OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-live-stop-{Guid.NewGuid()}.db");
        var script = Path.Combine(Path.GetTempPath(), $"dnscap-live-stop-{Guid.NewGuid()}.sh");
        var pidFile = Path.Combine(Path.GetTempPath(), $"dnscap-child-{Guid.NewGuid()}.pid");
        try
        {
            await File.WriteAllTextAsync(script, "#!/bin/sh\n/bin/echo $$ > '" + pidFile + "'\nexec /bin/sleep 60\n");
            var options = new CollectorOptions("/bin/sh", script, "172.31.19.60", path, 4096,
                "sensor", null, "https://example.test:20000", "dummy", null);
            var worker = new Worker(options, NullLogger<Worker>.Instance, new HttpClient(new NoOpHandler()));
            await worker.StartAsync(CancellationToken.None);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var pid = 0;
            while (pid == 0)
            {
                if (File.Exists(pidFile)) int.TryParse(await File.ReadAllTextAsync(pidFile, deadline.Token), out pid);
                if (pid == 0) await Task.Delay(20, deadline.Token);
            }
            await worker.StopAsync(deadline.Token);
            Assert.False(IsRunning(pid));
        }
        finally
        {
            File.Delete(script); File.Delete(pidFile);
            foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file);
        }
    }

    private static bool IsRunning(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
    }

    private sealed class NoOpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
