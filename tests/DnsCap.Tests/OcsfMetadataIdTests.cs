using DnsCap;

namespace DnsCap.Tests;

public class OcsfMetadataIdTests
{
    [Fact]
    public void MetadataUidRemainsEventSpecificAndOriginalTransactionIdIsNotEventUid()
    {
        var one = new DnsEvent(1, Guid.NewGuid(), 1_700_000_000, "sensor", "session", "nic", "client",
            "query", "192.0.2.10", "192.0.2.53", 50000, 53, "udp", "42",
            [new DnsQuestion("example.test", 1, 1)], [], null);
        var two = one with { EventId = Guid.NewGuid() };
        var a = OcsfDnsActivity.Map(one);
        var b = OcsfDnsActivity.Map(two);
        Assert.NotEqual(a["metadata"]!["uid"]!.GetValue<string>(), b["metadata"]!["uid"]!.GetValue<string>());
        Assert.Null(a["metadata"]!["original_event_uid"]);
        Assert.Equal("42", a["unmapped"]!["dns_transaction_id"]!.GetValue<string>());
    }
}
