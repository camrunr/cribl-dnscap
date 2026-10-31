using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class ReplayFailureTests
{
    [Fact]
    public async Task ReplayAcknowledges200EvenWhenCountIsZero()
    {
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-badcount-{Guid.NewGuid()}.db");
        try
        {
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1024 * 1024,
                "sensor", fixture, "https://example.test:20000", "placeholder", null);
            using var http = new HttpClient(new BadHandler());
            var worker = new Worker(options, NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
            await worker.StopAsync(CancellationToken.None);
            await using var queue = new EventQueue(path, 1024 * 1024);
            Assert.Equal(0, await queue.CountAsync());
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }

    private sealed class BadHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent("{\"message\":\"success\",\"count\":0}") });
    }
}
