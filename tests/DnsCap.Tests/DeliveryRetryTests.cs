using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class DeliveryRetryTests
{
    [Fact]
    public async Task UploaderWaitsLongerOnRepeatedFailureAndResetsOnSuccess()
    {
        var waits = new List<TimeSpan>();
        var results = new Queue<bool>([false, false, true]);
        using var cts = new CancellationTokenSource();
        await DeliveryRetry.RunAsync(() => Task.FromResult(results.Dequeue()), async delay =>
        {
            waits.Add(delay);
            if (waits.Count == 3) cts.Cancel();
            await Task.CompletedTask;
        }, cts.Token);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1)], waits);
    }
}
