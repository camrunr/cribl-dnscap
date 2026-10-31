using DnsCap;
using System.Text.Json;

namespace DnsCap.Tests;

public class OcsfDnsActivityTests
{
    private static readonly string Fixture = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "../../../../fixtures/tshark-4.6.9-live-ek.ndjson"));

    [Fact]
    public async Task QueryAndResponseMapToOcsf180DnsActivity()
    {
        using var reader = File.OpenText(Fixture);
        var observed = new List<DnsEvent>();
        await foreach (var evt in EkStreamReader.ReadAsync(reader, "dns-server", "session", "nic", "172.31.19.60"))
            observed.Add(evt);
        Assert.Equal(2, observed.Count);
        for (var i = 0; i < observed.Count; i++)
        {
            var doc = OcsfDnsActivity.Map(observed[i]);
            Assert.Equal(4003, doc["class_uid"]!.GetValue<int>());
            Assert.Equal(i == 0 ? 1 : 2, doc["activity_id"]!.GetValue<int>());
            Assert.Equal(i == 0 ? 400301 : 400302, doc["type_uid"]!.GetValue<int>());
            Assert.Equal(4, doc["category_uid"]!.GetValue<int>());
            Assert.Equal(1, doc["severity_id"]!.GetValue<int>());
            Assert.Equal("1.8.0", doc["metadata"]!["version"]!.GetValue<string>());
            Assert.Equal("DnsCap", doc["metadata"]!["product"]!["name"]!.GetValue<string>());
            Assert.Equal("dns-server", doc["metadata"]!["product"]!["uid"]!.GetValue<string>());
            Assert.Equal("172.31.24.89", doc["src_endpoint"]!["ip"]!.GetValue<string>());
            Assert.Equal(53, doc["dst_endpoint"]!["port"]!.GetValue<int>());
            Assert.Equal("dns.collector.test", doc["query"]!["hostname"]!.GetValue<string>());
            Assert.Equal("A", doc["query"]!["type"]!.GetValue<string>());
            Assert.Equal("udp", doc["connection_info"]!["protocol_name"]!.GetValue<string>());
            Assert.Equal("client", doc["unmapped"]!["observation_leg"]!.GetValue<string>());
            Assert.Equal("nic", doc["unmapped"]!["capture_interface"]!.GetValue<string>());
            Assert.True(doc["time"]!.GetValue<long>() > 1_000_000_000_000);
        }
        var response = OcsfDnsActivity.Map(observed[1]);
        Assert.Equal("172.31.19.60", response["answers"]![0]!["rdata"]!.GetValue<string>());
        Assert.Equal(0, response["rcode_id"]!.GetValue<int>());
        Assert.Equal("NoError", response["rcode"]!.GetValue<string>());
    }

    [Fact]
    public void MissingQuestionCannotFabricateRequiredHostname()
    {
        var evt = new DnsEvent(1, Guid.NewGuid(), 1_700_000_000, "sensor", "session", "nic", "client",
            "query", "192.0.2.1", "192.0.2.53", 54000, 53, "udp", "123", [], [], null);
        Assert.Throws<ArgumentException>(() => OcsfDnsActivity.Map(evt));
    }
}
