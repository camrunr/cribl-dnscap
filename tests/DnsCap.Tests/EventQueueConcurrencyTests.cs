using DnsCap;

namespace DnsCap.Tests;

public class EventQueueConcurrencyTests
{
    [Fact]
    public async Task HandlesConcurrentEnqueuesPeeksAndAcknowledgesWithoutCorruption()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-conc-{Guid.NewGuid()}.db");
        try
        {
            await using var queue = new EventQueue(path, 10_000_000);
            const int writerCount = 4;
            const int perWriter = 60;
            const int expectedTotal = writerCount * perWriter;

            var delivered = new HashSet<long>();
            using var doneWriting = new CancellationTokenSource();

            var writers = Enumerable.Range(0, writerCount).Select(w => Task.Run(async () =>
            {
                for (var i = 0; i < perWriter; i++)
                    await queue.EnqueueAsync($"{{\"w\":{w},\"i\":{i}}}");
            })).ToArray();

            var poller = Task.Run(async () =>
            {
                while (!doneWriting.IsCancellationRequested)
                {
                    _ = await queue.StatusAsync();
                    _ = await queue.CountAsync();
                    await Task.Delay(2);
                }
            });

            var consumer = Task.Run(async () =>
            {
                while (delivered.Count < expectedTotal)
                {
                    var batch = await queue.PeekAsync(15, 4096);
                    if (batch.Count == 0)
                    {
                        await Task.Delay(2);
                        continue;
                    }
                    foreach (var item in batch) delivered.Add(item.Id);
                    await queue.AcknowledgeAsync(batch.Select(x => x.Id));
                }
            });

            await Task.WhenAll(writers);
            await consumer.WaitAsync(TimeSpan.FromSeconds(15));
            doneWriting.Cancel();
            await poller;

            Assert.Equal(expectedTotal, delivered.Count);
            var status = await queue.StatusAsync();
            Assert.Equal(0, status.Count);
            Assert.Equal(0, status.Bytes);
        }
        finally
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file);
        }
    }

    [Fact]
    public async Task ReclaimsQuotaAccuratelyAfterAcknowledgeAndIgnoresDuplicateOrMissingIds()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-quota-{Guid.NewGuid()}.db");
        try
        {
            await using (var queue = new EventQueue(path, 20))
            {
                await queue.EnqueueAsync("1234567890");
                await queue.EnqueueAsync("abcdefghij");
                await Assert.ThrowsAsync<QueueFullException>(() => queue.EnqueueAsync("x"));

                var batch = await queue.PeekAsync(10, 100);
                Assert.Equal(2, batch.Count);
                // Pass duplicate IDs and a nonexistent ID to verify exact byte accounting.
                await queue.AcknowledgeAsync([batch[0].Id, batch[0].Id, 999_999L]);

                await queue.EnqueueAsync("0987654321");
                await Assert.ThrowsAsync<QueueFullException>(() => queue.EnqueueAsync("z"));
                var status = await queue.StatusAsync();
                Assert.Equal(2, status.Count);
                Assert.Equal(20, status.Bytes);
            }

            // Reopen and confirm initial _usedBytes matches persisted rows.
            await using (var reopened = new EventQueue(path, 20))
            {
                await Assert.ThrowsAsync<QueueFullException>(() => reopened.EnqueueAsync("z"));
                var rows = await reopened.PeekAsync(10, 100);
                await reopened.AcknowledgeAsync(rows.Select(x => x.Id));
                await reopened.EnqueueAsync("12345678901234567890");
                Assert.Equal(1, await reopened.CountAsync());
            }
        }
        finally
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file);
        }
    }
}
