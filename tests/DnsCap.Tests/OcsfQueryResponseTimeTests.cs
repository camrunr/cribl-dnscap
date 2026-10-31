using DnsCap;

namespace DnsCap.Tests;

public class OcsfQueryResponseTimeTests
{
    [Fact]
    public void MapsObservedTimeToActivitySpecificTimestamp()
    {
        var baseEvent = new DnsEvent(1, Guid.NewGuid(), 1_700_000_000.125, "sensor", "session", "nic", "client",
            "query", "192.0.2.10", "192.0.2.53", 55000, 53, "udp", "42",
            [new DnsQuestion("example.test", 1, 1)], [], null);
        var query = OcsfDnsActivity.Map(baseEvent);
        Assert.Equal(query["time"]!.GetValue<long>(), query["query_time"]!.GetValue<long>());
        Assert.Null(query["response_time"]);
        var response = OcsfDnsActivity.Map(baseEvent with { Kind = "response", SourceIp = "192.0.2.53", DestinationIp = "192.0.2.10", SourcePort = 53, DestinationPort = 55000 });
        Assert.Equal(response["time"]!.GetValue<long>(), response["response_time"]!.GetValue<long>());
        Assert.Null(response["query_time"]);
    }
}
