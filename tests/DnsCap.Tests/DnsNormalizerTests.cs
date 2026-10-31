using DnsCap;
using System.Text.Json;

namespace DnsCap.Tests;

public class DnsNormalizerTests
{
    [Fact]
    public void ParsesClientQueryAndResponseWithAnswer()
    {
        var input = """
        {"_source":{"layers":{"frame":{"frame.time_epoch":"1792260000.25"},"ip":{"ip.src":"172.31.24.89","ip.dst":"172.31.19.60"},"udp":{"udp.srcport":"53000","udp.dstport":"53"},"dns":{"dns.id":"1234","dns.flags.response":"0","dns.flags.opcode":"0","Queries":{"dns.collector.test: type A, class IN":{"dns.qry.name":"dns.collector.test","dns.qry.type":"1","dns.qry.class":"1"}}}}}}
        """;
        var query = DnsNormalizer.Parse(input, "sensor-1", "capture-1", "nic-1", "172.31.19.60");
        Assert.NotNull(query);
        Assert.Equal("query", query.Kind);
        Assert.Equal("client", query.ObservationLeg);
        Assert.Equal("dns.collector.test", query.Questions.Single().Name);
        Assert.Equal(1, query.Questions.Single().Type);
        Assert.Equal("udp", query.Transport);
        Assert.NotEqual(Guid.Empty, query.EventId);
        Assert.Equal(1792260000.25, query.Time);
        Assert.Null(query.ResponseCode);

        var response = DnsNormalizer.Parse(input.Replace("\"ip.src\":\"172.31.24.89\"", "\"ip.src\":\"172.31.19.60\"")
            .Replace("\"ip.dst\":\"172.31.19.60\"", "\"ip.dst\":\"172.31.24.89\"")
            .Replace("\"udp.srcport\":\"53000\"", "\"udp.srcport\":\"53\"")
            .Replace("\"udp.dstport\":\"53\"", "\"udp.dstport\":\"53000\"")
            .Replace("\"dns.flags.response\":\"0\"", "\"dns.flags.response\":\"1\"")
            .Replace("\"dns.flags.opcode\":\"0\"", "\"dns.flags.opcode\":\"0\",\"dns.flags.rcode\":\"0\",\"Answers\":{\"dns.collector.test: type A, class IN, addr 172.31.19.60\":{\"dns.a\":\"172.31.19.60\"}}"),
            "sensor-1", "capture-1", "nic-1", "172.31.19.60");
        Assert.NotNull(response);
        Assert.Equal("response", response.Kind);
        Assert.Equal(0, response.ResponseCode);
        Assert.Contains("172.31.19.60", response.Answers);
    }

    [Fact]
    public void ExcludesUpstreamAndMalformedInput()
    {
        var upstream = """{"_source":{"layers":{"frame":{"frame.time_epoch":"1"},"ip":{"ip.src":"172.31.19.60","ip.dst":"8.8.8.8"},"udp":{"udp.srcport":"50000","udp.dstport":"53"},"dns":{"dns.id":"1","dns.flags.response":"0","dns.flags.opcode":"0"}}}}""";
        Assert.Null(DnsNormalizer.Parse(upstream, "s", "c", "i", "172.31.19.60"));
        Assert.Null(DnsNormalizer.Parse("not json", "s", "c", "i", "172.31.19.60"));
    }
}
