using DnsCap;

namespace DnsCap.Tests;

public class RawDnsTextTests
{
    private static DnsEvent Event(string kind, int? rcode = null, IReadOnlyList<string>? answers = null) =>
        new(1, Guid.NewGuid(), 1792285243.177, "sensor", "session", "nic", "client", kind,
            kind == "response" ? "172.31.19.60" : "172.31.24.89",
            kind == "response" ? "172.31.24.89" : "172.31.19.60",
            kind == "response" ? 53 : 54189, kind == "response" ? 54189 : 53, "udp", "16397",
            [new DnsQuestion("dns.collector.test", 1, 1)], answers ?? [], rcode);

    [Fact]
    public void FormatsQueryAsSingleTextLine()
    {
        var line = RawDnsText.Format(Event("query"));
        Assert.Equal("2026-10-18T01:00:43.177Z query udp 172.31.24.89:54189 -> 172.31.19.60:53 txid=16397 dns.collector.test IN A", line);
        Assert.DoesNotContain('\n', line);
    }

    [Fact]
    public void FormatsResponseWithRcodeAndAnswers()
    {
        var line = RawDnsText.Format(Event("response", 0, ["93.184.216.34", "93.184.216.35"]));
        Assert.Equal("2026-10-18T01:00:43.177Z response udp 172.31.19.60:53 -> 172.31.24.89:54189 txid=16397 dns.collector.test IN A rcode=0 answers=93.184.216.34,93.184.216.35", line);
    }

    [Fact]
    public void StripsControlCharactersAndMarksMissingFields()
    {
        var evt = Event("response", 3) with { TransactionId = "", Questions = [], Answers = ["txt\nrecord"] };
        var line = RawDnsText.Format(evt);
        Assert.Equal("2026-10-18T01:00:43.177Z response udp 172.31.19.60:53 -> 172.31.24.89:54189 txid=- - rcode=3 answers=txt record", line);
        Assert.DoesNotContain('\n', line);
    }
}
