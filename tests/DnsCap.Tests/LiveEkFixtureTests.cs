using DnsCap;

namespace DnsCap.Tests;

public class LiveEkFixtureTests
{
    [Fact]
    public async Task ParsesActualWindowsCaptureRequestAndResponse()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));
        using var reader = File.OpenText(path);
        var events = new List<DnsEvent>();
        await foreach (var evt in EkStreamReader.ReadAsync(reader, "sensor", "session", "nic", "172.31.19.60")) events.Add(evt);
        Assert.Equal(2, events.Count);
        Assert.Equal("query", events[0].Kind);
        Assert.Equal("response", events[1].Kind);
        Assert.Equal("dns.collector.test", events[0].Questions.Single().Name);
        Assert.Equal("172.31.19.60", events[1].Answers.Single());
    }
}
