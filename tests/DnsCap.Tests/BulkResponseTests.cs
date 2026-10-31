using DnsCap;
using System.Net;

namespace DnsCap.Tests;

public class BulkResponseTests
{
    [Theory]
    [InlineData("{\"message\":\"success\",\"count\":0}")]
    [InlineData("{\"message\":\"success\",\"count\":1}")]
    [InlineData("{\"message\":\"failure\",\"count\":1}")]
    public async Task Acknowledges200RegardlessOfBody(string body)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-count-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 1024);
            await queue.EnqueueAsync("{\"event\":1}");
            await queue.EnqueueAsync("{\"event\":2}");
            using var client = new HttpClient(new ResponseHandler(body));
            var sender = new HttpBatchSender(client, new Uri("https://example.test/cribl/_bulk"), "Bearer placeholder");
            Assert.True(await sender.FlushAsync(queue, 10, 1024));
            Assert.Equal(0, await queue.CountAsync());
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }

    private sealed class ResponseHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
