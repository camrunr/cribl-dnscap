using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class ReplayDiagnosticTests
{
    [Fact]
    public async Task ReplayFailureReportsNon200HttpStatusWithoutToken()
    {
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-diag-{Guid.NewGuid()}.db");
        try
        {
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1_000_000,
                "sensor", fixture, "https://example.test:20000", "private-token", null);
            using var http = new HttpClient(new RefusalHandler());
            var worker = new Worker(options, NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Contains("401", error.Message);
            Assert.DoesNotContain("private-token", error.Message);
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }

    private sealed class RefusalHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized));
    }
}
