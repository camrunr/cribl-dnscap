using DnsCap;

namespace DnsCap.Tests;

public class OcsfResponseCodeTests
{
    [Theory]
    [InlineData(0, 0, "NoError")]
    [InlineData(3, 3, "NXDomain")]
    [InlineData(12, 24, "Unassigned")]
    [InlineData(3842, 25, "Reserved")]
    public void MapsDnsRcodesUsingOcsf18Enums(int dnsCode, int ocsfCode, string caption)
    {
        var evt = new DnsEvent(1, Guid.NewGuid(), 1_700_000_000, "sensor", "session", "nic", "client",
            "response", "192.0.2.53", "192.0.2.10", 53, 50000, "udp", "42",
            [new DnsQuestion("example.test", 1, 1)], [], dnsCode);
        var doc = OcsfDnsActivity.Map(evt);
        Assert.Equal(ocsfCode, doc["rcode_id"]!.GetValue<int>());
        Assert.Equal(caption, doc["rcode"]!.GetValue<string>());
        if (dnsCode != ocsfCode)
            Assert.Equal(dnsCode, doc["unmapped"]!["dns_rcode_numeric"]!.GetValue<int>());
    }
}
