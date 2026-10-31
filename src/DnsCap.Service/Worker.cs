using DnsCap;
using System.Diagnostics;
using System.Text.Json;

namespace DnsCap.Service;

public sealed class Worker(CollectorOptions options, ILogger<Worker> logger, HttpClient? httpClient = null) : BackgroundService
{
    public static async Task<long> InspectQueueAsync(CollectorOptions options)
    {
        await using var queue = new EventQueue(options.QueuePath, options.QueueMaxBytes);
        return await queue.CountAsync();
    }

    public bool ReplayCompleted { get; private set; }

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
                    if (!await sender.FlushAsync(queue, 1000, 1_000_000, stoppingToken))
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
            var backoff = TimeSpan.FromSeconds(1);
            while (!stoppingToken.IsCancellationRequested)
            {
                var session = Guid.NewGuid().ToString("N");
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
                finally
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                    try { await stderr; } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                }
                await Task.Delay(backoff, stoppingToken);
                backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 30));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            uploadCts.Cancel();
            try { await uploader; } catch (OperationCanceledException) when (uploadCts.IsCancellationRequested) { }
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
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private async Task CaptureReaderAsync(TextReader reader, EventQueue queue, string session, CancellationToken token)
    {
        await foreach (var evt in EkStreamReader.ReadAsync(reader, options.SensorId, session,
                           options.CaptureInterface, options.ServerIp, token))
        {
            try
            {
                await queue.EnqueueAsync(JsonSerializer.Serialize(OcsfDnsActivity.Map(evt)), token);
            }
            catch (QueueFullException)
            {
                logger.LogError("Capture event dropped: queue byte quota reached");
            }
        }
    }

    private async Task DrainErrorsAsync(TextReader reader, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(token);
            if (line is null) return;
            logger.LogWarning("TShark: {Diagnostic}", line);
        }
    }

    private async Task UploadLoopAsync(EventQueue queue, HttpBatchSender sender, CancellationToken token)
    {
        await DeliveryRetry.RunAsync(async () =>
        {
            try
            {
                var success = await sender.FlushAsync(queue, 1000, 1_000_000, token);
                if (!success)
                    logger.LogWarning("Cribl batch not acknowledged (HTTP {Status}); queue retained for retry", sender.LastStatusCode);
                else if (sender.LastBatchCount > 0)
                    logger.LogInformation("Cribl acknowledged {Count} queued events", sender.LastBatchCount);
                return success;
            }
            catch (Exception e) when ((e is HttpRequestException or TaskCanceledException) && !token.IsCancellationRequested)
            {
                logger.LogWarning("Cribl delivery failed; queue retained for retry: {Type}", e.GetType().Name);
                return false;
            }
        }, delay => Task.Delay(delay, token), token);
    }
}
