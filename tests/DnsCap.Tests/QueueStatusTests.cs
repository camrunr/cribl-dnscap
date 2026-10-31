using DnsCap;

namespace DnsCap.Tests;

public class QueueStatusTests
{
    [Fact]
    public async Task ReportsQueueRowsAndBytes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-status-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"a\":1}");
            await queue.EnqueueAsync("{\"a\":2}");
            var status = await queue.StatusAsync();
            Assert.Equal(2, status.Count);
            Assert.True(status.Bytes > 0);
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }
}
