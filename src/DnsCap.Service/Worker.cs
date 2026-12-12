using DnsCap;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DnsCap.Service;

public sealed class Worker(CollectorOptions options, ILogger<Worker> logger, HttpClient? httpClient = null) : BackgroundService
{
    private long _droppedMappingErrors;
    private long _droppedQueueFull;

    public static async Task<long> InspectQueueAsync(CollectorOptions options)
    {
        await using var queue = new EventQueue(options.QueuePath, options.QueueMaxBytes);
        return await queue.CountAsync();
    }

    public bool ReplayCompleted { get; private set; }
    public long DroppedMappingCount => Volatile.Read(ref _droppedMappingErrors);
    public long DroppedQueueFullCount => Volatile.Read(ref _droppedQueueFull);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        options.Validate();
        await using var queue = new EventQueue(options.QueuePath, options.QueueMaxBytes);
        if (options.ReplayPath is not null)
        {
            using var reader = File.OpenText(options.ReplayPath);
            await CaptureReaderAsync(reader, queue, "replay", stoppingToken);
            if (options.CriblUrl is not null)
            {
                using var ownedHttp = httpClient is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : null;
                var delivery = DeliverySettings.FromValues(options.CriblUrl, options.CriblToken!);
                var sender = new HttpBatchSender(httpClient ?? ownedHttp!, delivery.Endpoint, delivery.Authorization);
                while (await queue.CountAsync(stoppingToken) > 0)
                {
                    if (!await sender.FlushAsync(queue, options.BatchMaxEvents, options.BatchMaxBytes, stoppingToken))
                        throw new InvalidOperationException($"Replay batch not acknowledged (HTTP {sender.LastStatusCode}, {sender.LastOutcome}, sent={sender.LastBatchCount}); queue retained");
                }
            }
            ReplayCompleted = true;
            return;
        }

        using var ownedLiveHttp = httpClient is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : null;
        var liveHttp = httpClient ?? ownedLiveHttp;
        var liveDelivery = options.CriblUrl is null ? null : DeliverySettings.FromValues(options.CriblUrl, options.CriblToken!);
        var senderLive = liveDelivery is null ? null : new HttpBatchSender(liveHttp!, liveDelivery.Endpoint, liveDelivery.Authorization);
        using var uploadCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var uploader = senderLive is null ? Task.CompletedTask : UploadLoopAsync(queue, senderLive, uploadCts.Token);
        try
        {
            if (options.CaptureSource == "etw")
            {
                if (OperatingSystem.IsWindows()) await EtwSupervisorAsync(queue, stoppingToken);
                else throw new PlatformNotSupportedException("DNSCAP_CAPTURE_SOURCE=etw requires the Windows DNS Server role (Microsoft-Windows-DNSServer provider)");
            }
            else await TSharkSupervisorAsync(queue, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            uploadCts.Cancel();
            try { await uploader; } catch (OperationCanceledException) when (uploadCts.IsCancellationRequested) { }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task EtwSupervisorAsync(EventQueue queue, CancellationToken stoppingToken)
    {
        var captureInterface = string.IsNullOrWhiteSpace(options.CaptureInterface)
            ? DnsServerEtwEvents.ProviderName : options.CaptureInterface;
        var backoff = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            var session = Guid.NewGuid().ToString("N");
            var startedAt = DateTimeOffset.UtcNow;
            logger.LogInformation("ETW capture started session={Session} provider={Provider}", EtwCaptureSource.SessionName, DnsServerEtwEvents.ProviderName);
            try
            {
                await EnqueueEventsAsync(EtwCaptureSource.ReadAsync(options.SensorId, session, captureInterface,
                    diagnostic => logger.LogWarning("ETW: {Diagnostic}", diagnostic), stoppingToken), queue, stoppingToken);
                logger.LogWarning("ETW trace session ended; restarting");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError("Capture supervisor error ({Type}): {Message}; restarting", ex.GetType().Name, ex.Message);
            }
            if (DateTimeOffset.UtcNow - startedAt >= TimeSpan.FromSeconds(30))
                backoff = TimeSpan.FromSeconds(1);
            await Task.Delay(backoff, stoppingToken);
            backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 30));
        }
    }

    private async Task TSharkSupervisorAsync(EventQueue queue, CancellationToken stoppingToken)
    {
        var backoff = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            var session = Guid.NewGuid().ToString("N");
            var startedAt = DateTimeOffset.UtcNow;
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(options.TSharkPath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            foreach (var arg in TSharkCommand.Arguments(options.CaptureInterface)) process.StartInfo.ArgumentList.Add(arg);
            if (!process.Start()) throw new InvalidOperationException("Could not start TShark");
            logger.LogInformation("Capture started pid={Pid} interface={Interface}", process.Id, options.CaptureInterface);
            var stderr = DrainErrorsAsync(process.StandardError, stoppingToken);
            try
            {
                await CaptureReaderAsync(process.StandardOutput, queue, session, stoppingToken);
                await process.WaitForExitAsync(stoppingToken);
                logger.LogWarning("TShark exited with code {Code}; restarting", process.ExitCode);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError("Capture supervisor error ({Type}): {Message}; restarting", ex.GetType().Name, ex.Message);
            }
            finally
            {
                try
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                try { await process.WaitForExitAsync(CancellationToken.None); }
                catch (InvalidOperationException) { }
                try { await stderr; }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (IOException) { }
            }
            if (DateTimeOffset.UtcNow - startedAt >= TimeSpan.FromSeconds(30))
                backoff = TimeSpan.FromSeconds(1);
            await Task.Delay(backoff, stoppingToken);
            backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 30));
        }
    }

    public async Task<string> RunCaptureOnceAsync(string scriptPath, CancellationToken token)
    {
        await using var queue = new EventQueue(options.QueuePath, options.QueueMaxBytes);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(options.TSharkPath)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add(scriptPath);
        if (!process.Start()) throw new InvalidOperationException("Could not start test capture process");
        var stderr = DrainErrorsAsync(process.StandardError, token);
        try
        {
            await CaptureReaderAsync(process.StandardOutput, queue, "test", token);
            await process.WaitForExitAsync(token);
            await stderr;
            if (process.ExitCode != 0) throw new InvalidOperationException("Capture process failed");
            return "ok";
        }
        finally
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private Task CaptureReaderAsync(TextReader reader, EventQueue queue, string session, CancellationToken token) =>
        EnqueueEventsAsync(EkStreamReader.ReadAsync(reader, options.SensorId, session,
            options.CaptureInterface, options.ServerIp, token), queue, token);

    private const int EnqueueBatchLimit = 256;

    private async Task EnqueueEventsAsync(IAsyncEnumerable<DnsEvent> events, EventQueue queue, CancellationToken token)
    {
        var batch = new List<string>(EnqueueBatchLimit);
        await using var enumerator = events.GetAsyncEnumerator(token);
        var moved = enumerator.MoveNextAsync();
        while (await moved)
        {
            if (TrySerialize(enumerator.Current, out var payload)) batch.Add(payload);
            moved = enumerator.MoveNextAsync();
            // Commit when the batch is full or no further event is immediately available,
            // so bursts coalesce into one transaction without adding latency when idle.
            if (batch.Count >= EnqueueBatchLimit || (!moved.IsCompleted && batch.Count > 0))
                await CommitBatchAsync(queue, batch, token);
        }
        await CommitBatchAsync(queue, batch, token);
    }

    private bool TrySerialize(DnsEvent evt, out string payload)
    {
        try
        {
            payload = options.OutputFormat == "raw"
                ? new JsonObject
                {
                    ["_time"] = evt.Time, ["sensor_id"] = evt.SensorId,
                    ["capture_session_id"] = evt.CaptureSessionId,
                    ["capture_interface"] = evt.CaptureInterface,
                    ["_raw"] = RawDnsText.Format(evt)
                }.ToJsonString()
                : JsonSerializer.Serialize(OcsfDnsActivity.Map(evt));
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Interlocked.Increment(ref _droppedMappingErrors);
            logger.LogWarning("Capture event skipped ({Type}): {Reason}", ex.GetType().Name, ex.Message);
            payload = "";
            return false;
        }
    }

    private async Task CommitBatchAsync(EventQueue queue, List<string> batch, CancellationToken token)
    {
        if (batch.Count == 0) return;
        var accepted = await queue.EnqueueBatchAsync(batch, token);
        if (accepted < batch.Count)
        {
            Interlocked.Add(ref _droppedQueueFull, batch.Count - accepted);
            logger.LogError("Capture events dropped: queue byte quota reached ({Count} dropped)", batch.Count - accepted);
        }
        batch.Clear();
    }

    private async Task DrainErrorsAsync(TextReader reader, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(token);
                if (line is null) return;
                logger.LogWarning("TShark: {Diagnostic}", line);
            }
        }
        catch (IOException) { }
    }

    private async Task UploadLoopAsync(EventQueue queue, HttpBatchSender sender, CancellationToken token)
    {
        await DeliveryRetry.RunAsync(async () =>
        {
            try
            {
                // Drain back-to-back until the queue is observed empty, so sustained
                // throughput is bounded by network round trips rather than the retry delay.
                bool success;
                do
                {
                    success = await sender.FlushAsync(queue, options.BatchMaxEvents, options.BatchMaxBytes, token);
                    if (!success)
                        logger.LogWarning("Cribl batch not acknowledged (HTTP {Status}); queue retained for retry", sender.LastStatusCode);
                    else if (sender.LastBatchCount > 0)
                        logger.LogInformation("Cribl acknowledged {Count} queued events", sender.LastBatchCount);
                } while (success && sender.LastBatchCount > 0);
                return success;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning("Cribl delivery failed; queue retained for retry: {Type}", e.GetType().Name);
                return false;
            }
        }, delay => Task.Delay(delay, token), token);
    }
}
