using DnsCap;
using DnsCap.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace DnsCap.Tests;

public class ReplayInspectorTests
{
    [Fact]
    public async Task InspectionModeReportsQueuedCountWithoutStartingCapture()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-inspection-{Guid.NewGuid()}.db");
        try
        {
            await using (var queue = new EventQueue(path, 4096)) await queue.EnqueueAsync("{\"kind\":\"query\"}");
            var options = new CollectorOptions("unused", "", "172.31.19.60", path, 4096,
                "sensor", null, null, null, null);
            Assert.Equal(1, await Worker.InspectQueueAsync(options));
        }
        finally { foreach (var file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file); }
    }
}
