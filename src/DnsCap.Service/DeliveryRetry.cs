namespace DnsCap.Service;

public static class DeliveryRetry
{
    public static async Task RunAsync(Func<Task<bool>> attempt, Func<TimeSpan, Task> wait, CancellationToken token)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!token.IsCancellationRequested)
        {
            var success = await attempt();
            if (success) delay = TimeSpan.FromSeconds(1);
            await wait(delay);
            if (!success) delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
        }
    }
}
