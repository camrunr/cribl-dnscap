using DnsCap;
using System.Text.Json;

namespace DnsCap.Tests;

public class TSharkEkTests
{
    [Fact]
    public void ParsesFlattenedEkFieldsAndIgnoresIndexAction()
    {
        Assert.Null(DnsNormalizer.Parse("{\"index\":{\"_index\":\"packets\"}}", "s", "session", "nic", "172.31.19.60"));
        var frame = """{"timestamp":"1792260000250","layers":{"frame_time_epoch":"1792260000.25","ip_src":"172.31.24.89","ip_dst":"172.31.19.60","udp_srcport":"53000","udp_dstport":"53","dns_id":"0x1234","dns_flags_response":"0","dns_flags_opcode":"0","dns_qry_name":"dns.collector.test","dns_qry_type":"1","dns_qry_class":"1"}}""";
        var e = DnsNormalizer.Parse(frame, "s", "session", "nic", "172.31.19.60");
        Assert.NotNull(e);
        Assert.Equal("query", e.Kind);
        Assert.Equal("dns.collector.test", e.Questions.Single().Name);
    }
}
