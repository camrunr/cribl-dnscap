using DnsCap;

namespace DnsCap.Tests;

public class OcsfPreserveQuestionsTests
{
    [Fact]
    public void MultiQuestionMessagePreservesAdditionalQuestionsInUnmapped()
    {
        var evt = new DnsEvent(1, Guid.NewGuid(), 1_700_000_000, "sensor", "session", "nic", "client",
            "query", "192.0.2.10", "192.0.2.53", 52000, 53, "udp", "42",
            [new DnsQuestion("example.test", 1, 1), new DnsQuestion("example.test", 28, 1)], [], null);
        var obj = OcsfDnsActivity.Map(evt);
        Assert.Equal("example.test", obj["query"]!["hostname"]!.GetValue<string>());
        Assert.Single(obj["unmapped"]!["additional_questions"]!.AsArray());
        Assert.Equal(28, obj["unmapped"]!["additional_questions"]![0]!["type_id"]!.GetValue<int>());
    }
}
