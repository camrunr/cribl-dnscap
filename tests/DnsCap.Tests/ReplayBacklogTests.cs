using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class ReplayBacklogTests
{
    [Fact]
    public async Task ReplayFlushesDurableBacklogBeforeReportingCompletion()
    {
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-backlog-{Guid.NewGuid()}.db");
        try
        {
            await using (var queue = new EventQueue(path, 1_000_000))
                await queue.EnqueueAsync("{\"preexisting\":true}");
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1_000_000,
                "sensor", fixture, "https://example.test:20000", "placeholder", null);
            using var http = new HttpClient(new SuccessHandler());
            var worker = new Worker(options, NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(worker.ReplayCompleted);
            await worker.StopAsync(CancellationToken.None);
            await using var reopened = new EventQueue(path, 1_000_000);
            Assert.Equal(0, await reopened.CountAsync());
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }

    private sealed class SuccessHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = await request.Content!.ReadAsStringAsync(token);
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"success\",\"count\":3}") };
        }
    }
}
