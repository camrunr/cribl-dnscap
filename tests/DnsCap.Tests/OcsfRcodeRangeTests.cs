using DnsCap;

namespace DnsCap.Tests;

public class OcsfRcodeRangeTests
{
    [Fact]
    public void UnknownNegativeResponseCodeUsesOtherWithoutInventingUnassigned()
    {
        var evt = new DnsEvent(1, Guid.NewGuid(), 1_700_000_000, "sensor", "session", "nic", "client",
            "response", "192.0.2.53", "192.0.2.10", 53, 50000, "udp", "42",
            [new DnsQuestion("example.test", 1, 1)], [], -1);
        var doc = OcsfDnsActivity.Map(evt);
        Assert.Equal(99, doc["rcode_id"]!.GetValue<int>());
        Assert.Equal("Other", doc["rcode"]!.GetValue<string>());
        Assert.Equal(-1, doc["unmapped"]!["dns_rcode_numeric"]!.GetValue<int>());
    }
}
