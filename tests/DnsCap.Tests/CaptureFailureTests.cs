using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class CaptureFailureTests
{
    [Fact]
    public async Task MissingCaptureExecutableStopsWorkerInsteadOfQuietlyRunningUploader()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-missing-{Guid.NewGuid()}.db");
        try
        {
            var options = new CollectorOptions(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), "nic", "172.31.19.60", path, 4096,
                "sensor", null, "https://example.test:20000", "dummy", null);
            var worker = new Worker(options, NullLogger<Worker>.Instance, new HttpClient(new NoOpHandler()));
            await worker.StartAsync(CancellationToken.None);
            await Assert.ThrowsAnyAsync<Exception>(() => worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(3)));
            await worker.StopAsync(CancellationToken.None);
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }

    private sealed class NoOpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
