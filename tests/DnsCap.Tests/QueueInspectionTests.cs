using DnsCap;

namespace DnsCap.Tests;

public class QueueInspectionTests
{
    [Fact]
    public async Task CountsDurableRowsAfterReopen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-inspect-{Guid.NewGuid()}.db");
        try
        {
            await using (var queue = new EventQueue(path, 4096))
            {
                await queue.EnqueueAsync("{\"kind\":\"query\"}");
                await queue.EnqueueAsync("{\"kind\":\"response\"}");
            }
            await using var reopened = new EventQueue(path, 4096);
            Assert.Equal(2, await reopened.CountAsync());
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }
}
