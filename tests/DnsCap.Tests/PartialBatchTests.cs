using DnsCap;
using System.Net;

namespace DnsCap.Tests;

public class PartialBatchTests
{
    [Fact]
    public async Task Acknowledges200RegardlessOfResponseCount()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-partial-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"event\":1}");
            await queue.EnqueueAsync("{\"event\":2}");
            using var client = new HttpClient(new PartialHandler());
            var sender = new HttpBatchSender(client, new Uri("https://example.test/cribl/_bulk"), "Bearer placeholder");
            Assert.True(await sender.FlushAsync(queue, 10, 4096));
            Assert.Equal(0, await queue.CountAsync());
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class PartialHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("{\"message\":\"success\",\"count\":1}") });
    }
}
