using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace DnsCap.Tests;

public class WorkerResilienceTests
{
    private const string ZeroQuestionEkLine =
        """{"layers":{"frame":{"frame_frame_time_epoch":"2026-10-18T01:00:43.200000000Z"},"ip":{"ip_ip_src":"172.31.24.89","ip_ip_dst":"172.31.19.60"},"udp":{"udp_udp_srcport":"54190","udp_udp_dstport":"53"},"dns":{"dns_dns_flags_response":false,"dns_dns_flags_opcode":"0","dns_dns_id":"42"}}}""";

    private const string BlankHostnameEkLine =
        """{"layers":{"frame":{"frame_frame_time_epoch":"2026-10-18T01:00:43.210000000Z"},"ip":{"ip_ip_src":"172.31.24.89","ip_ip_dst":"172.31.19.60"},"udp":{"udp_udp_srcport":"54191","udp_udp_dstport":"53"},"dns":{"dns_dns_flags_response":false,"dns_dns_flags_opcode":"0","dns_dns_id":"43","dns_dns_qry_name":"   ","dns_dns_qry_type":"1","dns_dns_qry_class":"1"}}}""";

    [Fact]
    public async Task SkipsUnmappableDnsEventsWithoutAbortingCapture()
    {
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var fixtureLines = await File.ReadAllLinesAsync(fixture);
        var mixedPath = Path.Combine(Path.GetTempPath(), $"dnscap-mixed-{Guid.NewGuid()}.ndjson");
        var queuePath = Path.Combine(Path.GetTempPath(), $"dnscap-mixed-{Guid.NewGuid()}.db");
        try
        {
            await File.WriteAllLinesAsync(mixedPath, [
                fixtureLines[0],
                ZeroQuestionEkLine,
                BlankHostnameEkLine,
                fixtureLines[1]
            ]);

            var options = new CollectorOptions("unused", "nic", "172.31.19.60", queuePath, 1_000_000,
                "sensor", mixedPath, null, null, null);
            var worker = new Worker(options, NullLogger<Worker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
            await worker.StopAsync(CancellationToken.None);

            Assert.True(worker.ReplayCompleted);
            Assert.Equal(2, worker.DroppedMappingCount);
            await using var queue = new EventQueue(queuePath, 1_000_000);
            var rows = await queue.PeekAsync(10, 100_000);
            Assert.Equal(2, rows.Count);
            Assert.Equal(1, JsonDocument.Parse(rows[0].Json).RootElement.GetProperty("activity_id").GetInt32());
            Assert.Equal(2, JsonDocument.Parse(rows[1].Json).RootElement.GetProperty("activity_id").GetInt32());
        }
        finally
        {
            File.Delete(mixedPath);
            foreach (var file in new[] { queuePath, queuePath + "-wal", queuePath + "-shm" }) File.Delete(file);
        }
    }

    [Fact]
    public async Task LiveWorkerSurvivesUnmappablePacketsProcessRestartAndTransientHttpFailure()
    {
        if (OperatingSystem.IsWindows()) return;
        var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        var fixtureLines = await File.ReadAllLinesAsync(fixture);
        var inputPath = Path.Combine(Path.GetTempPath(), $"dnscap-live-input-{Guid.NewGuid()}.ndjson");
        var queuePath = Path.Combine(Path.GetTempPath(), $"dnscap-live-res-{Guid.NewGuid()}.db");
        var scriptPath = Path.Combine(Path.GetTempPath(), $"dnscap-live-res-{Guid.NewGuid()}.sh");
        var counterPath = Path.Combine(Path.GetTempPath(), $"dnscap-live-runs-{Guid.NewGuid()}.txt");
        try
        {
            await File.WriteAllLinesAsync(inputPath, [
                fixtureLines[0],
                ZeroQuestionEkLine,
                fixtureLines[1]
            ]);

            // First invocation emits mixed lines and exits non-zero; second emits lines and sleeps until stopped.
            var escapedInput = inputPath.Replace("'", "'\\''");
            var escapedCounter = counterPath.Replace("'", "'\\''");
            await File.WriteAllTextAsync(scriptPath,
                "#!/bin/sh\n" +
                $"echo run >> '{escapedCounter}'\n" +
                $"runs=$(wc -l < '{escapedCounter}')\n" +
                $"cat '{escapedInput}'\n" +
                "if [ \"$runs\" -eq 1 ]; then exit 2; fi\n" +
                "exec /bin/sleep 30\n");

            var handler = new FlakyHandler();
            using var http = new HttpClient(handler);
            var options = new CollectorOptions("/bin/sh", scriptPath, "172.31.19.60", queuePath, 1_000_000,
                "sensor", null, "https://example.test:20000", "dummy", null);
            var worker = new Worker(options, NullLogger<Worker>.Instance, http);
            await worker.StartAsync(CancellationToken.None);

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            while (handler.DeliveredLines.Count < 4)
                await Task.Delay(50, deadline.Token);

            await worker.StopAsync(deadline.Token);

            Assert.True(worker.DroppedMappingCount >= 2);
            Assert.True(handler.FailedAttempts >= 1);
            Assert.True(handler.DeliveredLines.Count >= 4);
            Assert.True(File.ReadAllLines(counterPath).Length >= 2);
        }
        finally
        {
            File.Delete(inputPath);
            File.Delete(scriptPath);
            File.Delete(counterPath);
            foreach (var file in new[] { queuePath, queuePath + "-wal", queuePath + "-shm" }) File.Delete(file);
        }
    }

    private sealed class FlakyHandler : HttpMessageHandler
    {
        private int _calls;
        public int FailedAttempts;
        public ConcurrentBag<string> DeliveredLines { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = await request.Content!.ReadAsStringAsync(token);
            if (Interlocked.Increment(ref _calls) == 1)
            {
                Interlocked.Increment(ref FailedAttempts);
                throw new HttpRequestException("Simulated transient network error");
            }
            foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                DeliveredLines.Add(line);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"message\":\"success\"}")
            };
        }
    }
}
