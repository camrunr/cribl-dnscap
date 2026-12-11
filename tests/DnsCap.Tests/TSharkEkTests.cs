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

    [Fact]
    public void ParsesTShark42HexQryClassAndTransactionIdIntoOcsf()
    {
        var frame = """{"timestamp":"1792285243177","layers":{"frame":{"frame_frame_time_epoch":"2026-10-18T01:00:43.177329700Z"},"ip":{"ip_ip_src":"172.17.0.1","ip_ip_dst":"172.17.0.2"},"udp":{"udp_udp_srcport":"54189","udp_udp_dstport":"53"},"dns":{"dns_dns_id":"0x1234","dns_dns_flags_response":false,"dns_dns_flags_opcode":"0","dns_dns_qry_name":"example.com","dns_dns_qry_type":"1","dns_dns_qry_class":"0x0001"}}}""";
        var e = DnsNormalizer.Parse(frame, "sensor", "session", "eth0", "172.17.0.2");
        Assert.NotNull(e);
        var q = Assert.Single(e.Questions);
        Assert.Equal("example.com", q.Name);
        Assert.Equal(1, q.Type);
        Assert.Equal(1, q.Class);

        var ocsf = OcsfDnsActivity.Map(e);
        Assert.Equal("example.com", ocsf["query"]!["hostname"]!.GetValue<string>());
        Assert.Equal("IN", ocsf["query"]!["class"]!.GetValue<string>());
        Assert.Equal((ushort)0x1234, ocsf["query"]!["packet_uid"]!.GetValue<ushort>());
    }
}
