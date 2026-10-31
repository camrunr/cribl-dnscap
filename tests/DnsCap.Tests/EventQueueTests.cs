using DnsCap;

namespace DnsCap.Tests;

public class EventQueueTests
{
    [Fact]
    public async Task PersistsAcrossReopenAndDeletesOnlyAcknowledgedRows()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-{Guid.NewGuid()}.db");
        try
        {
            await using (var queue = new EventQueue(path, 4096))
            {
                await queue.EnqueueAsync("{\"id\":1}");
                await queue.EnqueueAsync("{\"id\":2}");
            }
            await using (var queue = new EventQueue(path, 4096))
            {
                var batch = await queue.PeekAsync(10, 1000);
                Assert.Equal(2, batch.Count);
                Assert.Equal("{\"id\":1}", batch[0].Json);
                await queue.AcknowledgeAsync([batch[0].Id]);
                Assert.Single(await queue.PeekAsync(10, 1000));
                Assert.Equal("{\"id\":2}", (await queue.PeekAsync(10, 1000))[0].Json);
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task QuotaRejectsNewRowsWithoutDeletingOldOnes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 12);
            await queue.EnqueueAsync("12345678");
            await Assert.ThrowsAsync<QueueFullException>(() => queue.EnqueueAsync("12345678"));
            Assert.Single(await queue.PeekAsync(10, 1000));
        }
        finally { File.Delete(path); }
    }
}
