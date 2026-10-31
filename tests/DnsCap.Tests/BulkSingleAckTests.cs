using DnsCap;
using System.Net;

namespace DnsCap.Tests;

public class BulkSingleAckTests
{
    [Fact]
    public async Task SingleLineWithOneAcceptedEventIsAcknowledged()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-single-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 1024);
            await queue.EnqueueAsync("{\"event\":1}");
            using var client = new HttpClient(new OneHandler());
            var sender = new HttpBatchSender(client, new Uri("https://example.test/cribl/_bulk"), "Bearer placeholder");
            Assert.True(await sender.FlushAsync(queue, 1, 1024));
            Assert.Equal(0, await queue.CountAsync());
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class OneHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("{\"message\":\"success\",\"count\":1}") });
    }
}
