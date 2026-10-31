using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace DnsCap.Tests;

public class ReplayFlushTests
{
    [Fact]
    public async Task ReplayFlushesExistingQueueToSenderWhenDeliveryIsConfigured()
    {
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-flush-{Guid.NewGuid()}.db");
        try
        {
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", path, 1024 * 1024,
                "sensor", fixture, "https://example.test:20000", "not-a-secret", null);
            using var http = new HttpClient(new MockHandler());
            var worker = new Worker(options, NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
            await worker.StopAsync(CancellationToken.None);
            await using var queue = new EventQueue(path, 1024 * 1024);
            Assert.Equal(0, await queue.CountAsync());
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }

    private sealed class MockHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var text = await request.Content!.ReadAsStringAsync(token);
            var count = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
            return new(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("{\"message\":\"success\",\"count\":2}")
            };
        }
    }
}
