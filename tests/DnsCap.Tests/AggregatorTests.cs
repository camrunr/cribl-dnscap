using DnsCap;

namespace DnsCap.Tests;

public class AggregatorTests
{
    private static DnsEvent Event(double time, string kind = "query", int? rcode = null) =>
        new(1, Guid.NewGuid(), time, "sensor", "session", "nic", "client", kind,
            "172.31.24.89", "172.31.19.60", 50000, 53, "udp", "123",
            [new DnsQuestion("example.test", 1, 1)], [], rcode);

    [Fact]
    public void GroupsByConfiguredDimensionsAndWindow()
    {
        var agg = new WindowAggregator(60, ["kind", "query_name", "response_code"]);
        Assert.Empty(agg.Add(Event(120, "query")));
        Assert.Empty(agg.Add(Event(121, "query")));
        Assert.Empty(agg.Add(Event(122, "response", 0)));
        var flushed = agg.Add(Event(180));
        Assert.Equal(2, flushed.Count);
        Assert.Contains(flushed, x => x.Count == 2 && x.Dimensions["kind"] == "query" && x.Dimensions["query_name"] == "example.test");
        Assert.Contains(flushed, x => x.Count == 1 && x.Dimensions["response_code"] == "0");
    }

    [Fact]
    public void RejectsUnsupportedDimensions()
    {
        Assert.Throws<ArgumentException>(() => new WindowAggregator(60, ["secrets"]));
    }
}
