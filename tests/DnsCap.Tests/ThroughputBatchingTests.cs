using DnsCap;
using DnsCap.Service;
using System.Net;

namespace DnsCap.Tests;

public class ThroughputBatchingTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }

    [Fact]
    public async Task EnqueueBatchCommitsAllEventsInOneCall()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-batch-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 1_000_000);
            var batch = Enumerable.Range(0, 500).Select(i => $"{{\"n\":{i}}}").ToArray();
            Assert.Equal(500, await queue.EnqueueBatchAsync(batch));
            var status = await queue.StatusAsync();
            Assert.Equal(500, status.Count);
            Assert.Equal(batch.Sum(x => x.Length), status.Bytes);
            var peeked = await queue.PeekAsync(3, int.MaxValue);
            Assert.Equal(["{\"n\":0}", "{\"n\":1}", "{\"n\":2}"], peeked.Select(x => x.Json));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task EnqueueBatchSkipsEventsBeyondQuotaButKeepsSmallerOnes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-batch-quota-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 20);
            Assert.Equal(2, await queue.EnqueueBatchAsync(["12345678", "123456789012345678901", "12345678"]));
            Assert.Equal(2, (await queue.StatusAsync()).Count);
            Assert.Equal(0, await queue.EnqueueBatchAsync(["12345678"]));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task EnqueueBatchSurvivesReopen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-batch-reopen-{Guid.NewGuid()}.db");
        try
        {
            await using (var queue = new EventQueue(path, 1_000_000))
                Assert.Equal(2, await queue.EnqueueBatchAsync(["{\"a\":1}", "{\"a\":2}"]));
            await using var reopened = new EventQueue(path, 1_000_000);
            Assert.Equal(2, await reopened.CountAsync());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task SenderPostsGzipNdjsonThatRoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-gzip-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 1_000_000);
            await queue.EnqueueBatchAsync(["{\"_raw\":\"line one\",\"_time\":1.5}", "{\"_raw\":\"line two\",\"_time\":2.5}"]);
            HttpRequestMessage? seen = null;
            string? body = null;
            using var http = new HttpClient(new StubHandler(async (request, token) =>
            {
                seen = request;
                body = await RequestBody.ReadAsync(request, token);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"success\",\"count\":2}") };
            }));
            var sender = new HttpBatchSender(http, new Uri("https://cribl.test/cribl/_bulk"), "Bearer test-value",
                () => DateTimeOffset.FromUnixTimeSeconds(100));
            Assert.True(await sender.FlushAsync(queue, 1000, 1_000_000));
            Assert.NotNull(seen);
            Assert.Contains("gzip", seen.Content!.Headers.ContentEncoding);
            Assert.Equal("application/ndjson", seen.Content.Headers.ContentType!.MediaType);
            var lines = body!.TrimEnd('\n').Split('\n');
            Assert.Equal(2, lines.Length);
            Assert.Contains("\"transmit_time\":100000", lines[0]);
            Assert.Contains("line one", lines[0]);
            Assert.Contains("line two", lines[1]);
            Assert.Equal(0, await queue.CountAsync());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ReplayDeliversWholeBacklogInFullBatches()
    {
        var queuePath = Path.Combine(Path.GetTempPath(), $"dnscap-drain-{Guid.NewGuid()}.db");
        var replayPath = Path.Combine(Path.GetTempPath(), $"dnscap-drain-{Guid.NewGuid()}.ndjson");
        try
        {
            // 2,500 queued events require three 1,000-event batches; replay mode
            // flushes in a tight loop and fails the run if any batch is refused.
            var fixture = File.ReadAllLines(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../fixtures/tshark-4.6.9-live-ek.ndjson")));
            File.WriteAllLines(replayPath, Enumerable.Repeat(fixture, 1250).SelectMany(x => x));
            var batchSizes = new List<int>();
            using var http = new HttpClient(new StubHandler(async (request, token) =>
            {
                var body = await RequestBody.ReadAsync(request, token);
                batchSizes.Add(body.TrimEnd('\n').Split('\n').Length);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"success\"}") };
            }));
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", queuePath, 100_000_000,
                "sensor", replayPath, "https://cribl.test:20000", "test-value", "raw");
            var worker = new Worker(options, Microsoft.Extensions.Logging.Abstractions.NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!;
            Assert.True(worker.ReplayCompleted);
            Assert.Equal(2500, batchSizes.Sum());
            Assert.Contains(1000, batchSizes);
        }
        finally
        {
            File.Delete(queuePath);
            File.Delete(replayPath);
        }
    }

    [Fact]
    public async Task LiveUploadLoopDrainsBacklogFasterThanRetryPacing()
    {
        if (OperatingSystem.IsWindows()) return;
        var fixture = await File.ReadAllLinesAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../fixtures/tshark-4.6.9-live-ek.ndjson")));
        var inputPath = Path.Combine(Path.GetTempPath(), $"dnscap-drain-live-{Guid.NewGuid()}.ndjson");
        var queuePath = Path.Combine(Path.GetTempPath(), $"dnscap-drain-live-{Guid.NewGuid()}.db");
        var scriptPath = Path.Combine(Path.GetTempPath(), $"dnscap-drain-live-{Guid.NewGuid()}.sh");
        try
        {
            await File.WriteAllLinesAsync(inputPath, Enumerable.Repeat(fixture, 1250).SelectMany(x => x));
            await File.WriteAllTextAsync(scriptPath,
                $"#!/bin/sh\ncat '{inputPath.Replace("'", "'\\''")}'\nexec /bin/sleep 30\n");
            var arrivals = new List<(DateTimeOffset At, int Lines)>();
            using var http = new HttpClient(new StubHandler(async (request, token) =>
            {
                var body = await RequestBody.ReadAsync(request, token);
                lock (arrivals) arrivals.Add((DateTimeOffset.UtcNow, body.TrimEnd('\n').Split('\n').Length));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"success\"}") };
            }));
            var options = new CollectorOptions("/bin/sh", scriptPath, "172.31.19.60", queuePath, 100_000_000,
                "sensor", null, "https://cribl.test:20000", "test-value", "raw");
            var worker = new Worker(options, Microsoft.Extensions.Logging.Abstractions.NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            while (true)
            {
                lock (arrivals) { if (arrivals.Sum(x => x.Lines) >= 2500) break; }
                await Task.Delay(25, deadline.Token);
            }
            await worker.StopAsync(deadline.Token);
            lock (arrivals)
            {
                // The 2,500-event backlog needs at least three 1,000-event batches; the old
                // fixed one-batch-per-second pacing would stretch delivery over 2+ seconds.
                Assert.True(arrivals.Count >= 3);
                var window = (arrivals[^1].At - arrivals[0].At).TotalMilliseconds;
                Assert.True(window < 1500, $"backlog took {window:F0} ms across {arrivals.Count} batches");
            }
        }
        finally
        {
            File.Delete(inputPath);
            File.Delete(scriptPath);
            foreach (var file in new[] { queuePath, queuePath + "-wal", queuePath + "-shm" }) File.Delete(file);
        }
    }
}
