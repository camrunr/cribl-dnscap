using DnsCap.Service;
using System.Net;

namespace DnsCap.Tests;

public class BatchSizeConfigTests
{
    private static Func<string, string?> Env(Dictionary<string, string> values) =>
        key => values.GetValueOrDefault(key);

    private static readonly Dictionary<string, string> Delivery = new()
    {
        ["DNSCAP_CRIBL_URL"] = "https://example.test:20000",
        ["DNSCAP_CRIBL_TOKEN"] = "test-value"
    };

    [Fact]
    public void DefaultsMatchShippedBatchLimits()
    {
        var options = CollectorOptions.FromValues(Env(Delivery), isWindows: true);
        Assert.Equal(1000, options.BatchMaxEvents);
        Assert.Equal(1_000_000, options.BatchMaxBytes);
        options.Validate();
    }

    [Fact]
    public void EnvironmentOverridesBatchLimits()
    {
        var env = new Dictionary<string, string>(Delivery)
        {
            ["DNSCAP_BATCH_MAX_EVENTS"] = "5000",
            ["DNSCAP_BATCH_MAX_BYTES"] = "5000000"
        };
        var options = CollectorOptions.FromValues(Env(env), isWindows: true);
        Assert.Equal(5000, options.BatchMaxEvents);
        Assert.Equal(5_000_000, options.BatchMaxBytes);
        options.Validate();
    }

    [Theory]
    [InlineData("DNSCAP_BATCH_MAX_EVENTS", "0")]
    [InlineData("DNSCAP_BATCH_MAX_EVENTS", "-5")]
    [InlineData("DNSCAP_BATCH_MAX_EVENTS", "many")]
    [InlineData("DNSCAP_BATCH_MAX_BYTES", "0")]
    [InlineData("DNSCAP_BATCH_MAX_BYTES", "1.5")]
    public void RejectsNonPositiveOrNonNumericBatchLimits(string key, string value)
    {
        var env = new Dictionary<string, string>(Delivery) { [key] = value };
        var ex = Assert.Throws<ArgumentException>(() => CollectorOptions.FromValues(Env(env), isWindows: true));
        Assert.Contains(key, ex.Message);
    }

    [Fact]
    public async Task ConfiguredBatchLimitCapsEventsPerPost()
    {
        var queuePath = Path.Combine(Path.GetTempPath(), $"dnscap-batchcfg-{Guid.NewGuid()}.db");
        var replayPath = Path.Combine(Path.GetTempPath(), $"dnscap-batchcfg-{Guid.NewGuid()}.ndjson");
        try
        {
            var fixture = await File.ReadAllLinesAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../fixtures/tshark-4.6.9-live-ek.ndjson")));
            await File.WriteAllLinesAsync(replayPath, Enumerable.Repeat(fixture, 5).SelectMany(x => x));
            var batchSizes = new List<int>();
            using var http = new HttpClient(new StubHandler(async (request, token) =>
            {
                var body = await RequestBody.ReadAsync(request, token);
                batchSizes.Add(body.TrimEnd('\n').Split('\n').Length);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"success\"}") };
            }));
            var options = new CollectorOptions("unused", "nic", "172.31.19.60", queuePath, 100_000_000,
                "sensor", replayPath, "https://cribl.test:20000", "test-value", "raw") { BatchMaxEvents = 3 };
            var worker = new Worker(options, Microsoft.Extensions.Logging.Abstractions.NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!;
            Assert.True(worker.ReplayCompleted);
            Assert.Equal(10, batchSizes.Sum());
            Assert.All(batchSizes, size => Assert.True(size <= 3));
        }
        finally
        {
            File.Delete(queuePath);
            File.Delete(replayPath);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
