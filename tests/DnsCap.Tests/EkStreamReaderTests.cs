using DnsCap;

namespace DnsCap.Tests;

public class EkStreamReaderTests
{
    [Fact]
    public async Task SkipsIndexActionsAndEmitsOnlyNormalizedDnsEvents()
    {
        var input = """
        {"index":{"_index":"packets"}}
        {"timestamp":"1","layers":{"frame_time_epoch":"1","ip_src":"172.31.24.89","ip_dst":"172.31.19.60","udp_srcport":"53000","udp_dstport":"53","dns_id":"123","dns_flags_response":"0","dns_flags_opcode":"0","dns_qry_name":"dns.collector.test","dns_qry_type":"1","dns_qry_class":"1"}}
        """;
        using var stream = new StringReader(input);
        var events = new List<DnsEvent>();
        await foreach (var evt in EkStreamReader.ReadAsync(stream, "s", "capture", "nic", "172.31.19.60")) events.Add(evt);
        Assert.Single(events);
        Assert.Equal("dns.collector.test", events[0].Questions.Single().Name);
    }
}
