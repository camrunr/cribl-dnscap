using DnsCap;

namespace DnsCap.Tests;

public class QueueSplitTests
{
    [Fact]
    public async Task CanInspectIdsAndAcknowledgeOneKnownRowWithoutDeletingOthers()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-split-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 4096);
            await queue.EnqueueAsync("{\"kind\":\"query\"}");
            await queue.EnqueueAsync("{\"kind\":\"response\"}");
            var first = (await queue.PeekAsync(1, 4096)).Single();
            await queue.AcknowledgeAsync([first.Id]);
            Assert.Equal(1, await queue.CountAsync());
            Assert.Equal("{\"kind\":\"response\"}", (await queue.PeekAsync(10, 4096)).Single().Json);
        }
        finally { foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f); }
    }
}
