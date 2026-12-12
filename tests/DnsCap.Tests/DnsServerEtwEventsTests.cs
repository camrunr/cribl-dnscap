using DnsCap;

namespace DnsCap.Tests;

public class DnsServerEtwEventsTests
{
    private static Func<string, object?> Payload(Dictionary<string, object?> values) =>
        name => values.GetValueOrDefault(name);

    private static byte[] QueryPacket => [.. DnsWireFormatTests.Header(16397, false, 0, 0, 1, 0),
        .. DnsWireFormatTests.Question("dns.collector.test", 1, 1)];

    private static byte[] ResponsePacket => [.. DnsWireFormatTests.Header(16397, true, 0, 0, 1, 1),
        .. DnsWireFormatTests.Question("dns.collector.test", 1, 1),
        .. DnsWireFormatTests.Answer([0xC0, 0x0C], 1, [172, 31, 19, 60])];

    [Fact]
    public void MapsQueryReceivedToClientLegQueryEvent()
    {
        var evt = DnsServerEtwEvents.Map(256, 1792285243.177, Payload(new()
        {
            ["TCP"] = 0, ["InterfaceIP"] = "172.31.19.60", ["Source"] = "172.31.24.89", ["RD"] = 1,
            ["QNAME"] = "dns.collector.test.", ["QTYPE"] = 1, ["XID"] = 16397, ["Port"] = 54189,
            ["Flags"] = 288, ["PacketData"] = QueryPacket
        }), "resolver-01", "session", "Microsoft-Windows-DNSServer");
        Assert.NotNull(evt);
        Assert.Equal("query", evt.Kind);
        Assert.Equal("client", evt.ObservationLeg);
        Assert.Equal(1792285243.177, evt.Time);
        Assert.Equal(("172.31.24.89", 54189, "172.31.19.60", 53), (evt.SourceIp, evt.SourcePort, evt.DestinationIp, evt.DestinationPort));
        Assert.Equal("udp", evt.Transport);
        Assert.Equal("16397", evt.TransactionId);
        Assert.Equal(new DnsQuestion("dns.collector.test", 1, 1), Assert.Single(evt.Questions));
        Assert.Empty(evt.Answers);
        Assert.Null(evt.ResponseCode);
    }

    [Fact]
    public void MapsResponseSuccessWithAnswersFromPacketData()
    {
        var evt = DnsServerEtwEvents.Map(257, 1792285243.179, Payload(new()
        {
            ["TCP"] = 0, ["InterfaceIP"] = "172.31.19.60", ["Destination"] = "172.31.24.89",
            ["QNAME"] = "dns.collector.test.", ["QTYPE"] = 1, ["XID"] = 16397, ["RCODE"] = 0,
            ["Port"] = 54189, ["PacketData"] = ResponsePacket
        }), "resolver-01", "session", "Microsoft-Windows-DNSServer");
        Assert.NotNull(evt);
        Assert.Equal("response", evt.Kind);
        Assert.Equal(("172.31.19.60", 53, "172.31.24.89", 54189), (evt.SourceIp, evt.SourcePort, evt.DestinationIp, evt.DestinationPort));
        Assert.Equal(0, evt.ResponseCode);
        Assert.Equal(new DnsQuestion("dns.collector.test", 1, 1), Assert.Single(evt.Questions));
        Assert.Equal(["172.31.19.60"], evt.Answers);
    }

    [Fact]
    public void MapsResponseFailureWithRcodeAndTcpTransport()
    {
        var evt = DnsServerEtwEvents.Map(258, 1000.5, Payload(new()
        {
            ["TCP"] = 1, ["InterfaceIP"] = "2001:db8::53", ["Destination"] = "2001:db8::10",
            ["Reason"] = "NXDOMAIN", ["QNAME"] = "missing.example.test.", ["QTYPE"] = 28,
            ["XID"] = 0x400d, ["RCODE"] = 3, ["Port"] = 51022
        }), "sensor", "session", "nic");
        Assert.NotNull(evt);
        Assert.Equal(("response", "tcp", 3), (evt.Kind, evt.Transport, evt.ResponseCode));
        Assert.Equal("16397", evt.TransactionId);
        Assert.Equal(new DnsQuestion("missing.example.test", 28, 1), Assert.Single(evt.Questions));
    }

    [Fact]
    public void AcceptsHexStringPacketDataAndStringNumbers()
    {
        var evt = DnsServerEtwEvents.Map(256, 1, Payload(new()
        {
            ["TCP"] = "0", ["InterfaceIP"] = "172.31.19.60", ["Source"] = "172.31.24.89",
            ["QNAME"] = "dns.collector.test.", ["QTYPE"] = "1", ["XID"] = "16397", ["Port"] = "54189",
            ["PacketData"] = "0x" + Convert.ToHexString(QueryPacket)
        }), "sensor", "session", "nic");
        Assert.NotNull(evt);
        Assert.Equal(new DnsQuestion("dns.collector.test", 1, 1), Assert.Single(evt.Questions));
    }

    [Fact]
    public void FallsBackToQnameFieldsWhenPacketDataMissingOrMalformed()
    {
        foreach (var packetData in new object?[] { null, new byte[] { 1, 2 }, "zz" })
        {
            var evt = DnsServerEtwEvents.Map(256, 1, Payload(new()
            {
                ["TCP"] = 0, ["InterfaceIP"] = "172.31.19.60", ["Source"] = "172.31.24.89",
                ["QNAME"] = "dns.collector.test.", ["QTYPE"] = 1, ["XID"] = 7, ["Port"] = 54189,
                ["PacketData"] = packetData
            }), "sensor", "session", "nic");
            Assert.NotNull(evt);
            Assert.Equal(new DnsQuestion("dns.collector.test", 1, 1), Assert.Single(evt.Questions));
        }
    }

    [Fact]
    public void IgnoresOtherAnalyticEventsAndNonStandardOpcodes()
    {
        Dictionary<string, object?> fields = new()
        {
            ["TCP"] = 0, ["InterfaceIP"] = "172.31.19.60", ["Source"] = "172.31.24.89",
            ["Destination"] = "172.31.24.89", ["QNAME"] = "example.test.", ["QTYPE"] = 1,
            ["XID"] = 7, ["Port"] = 54189
        };
        foreach (var eventId in new[] { 259, 260, 261, 263, 280, 515 })
            Assert.Null(DnsServerEtwEvents.Map(eventId, 1, Payload(fields), "sensor", "session", "nic"));
        var update = new Dictionary<string, object?>(fields)
        {
            ["PacketData"] = (byte[])[.. DnsWireFormatTests.Header(7, false, 5, 0, 0, 0)]
        };
        Assert.Null(DnsServerEtwEvents.Map(256, 1, Payload(update), "sensor", "session", "nic"));
    }

    [Fact]
    public void RejectsEventsMissingAddressesOrPort()
    {
        Assert.Null(DnsServerEtwEvents.Map(256, 1, Payload(new() { ["Source"] = "172.31.24.89", ["Port"] = 1 }), "s", "s", "n"));
        Assert.Null(DnsServerEtwEvents.Map(256, 1, Payload(new() { ["InterfaceIP"] = "172.31.19.60", ["Port"] = 1 }), "s", "s", "n"));
        Assert.Null(DnsServerEtwEvents.Map(257, 1, Payload(new() { ["InterfaceIP"] = "a", ["Destination"] = "b" }), "s", "s", "n"));
    }

    [Fact]
    public void RawAndOcsfFormattingMatchPacketCapturePath()
    {
        var evt = DnsServerEtwEvents.Map(257, 1792285243.179, Payload(new()
        {
            ["TCP"] = 0, ["InterfaceIP"] = "172.31.19.60", ["Destination"] = "172.31.24.89",
            ["QNAME"] = "dns.collector.test.", ["QTYPE"] = 1, ["XID"] = 16397, ["RCODE"] = 0,
            ["Port"] = 54189, ["PacketData"] = ResponsePacket
        }), "resolver-01", "session", "Microsoft-Windows-DNSServer");
        Assert.NotNull(evt);
        Assert.Equal(
            "2026-10-18T01:00:43.179Z response udp 172.31.19.60:53 -> 172.31.24.89:54189 txid=16397 dns.collector.test IN A rcode=0 answers=172.31.19.60",
            RawDnsText.Format(evt));
        var ocsf = OcsfDnsActivity.Map(evt);
        Assert.Equal(2, ocsf["activity_id"]!.GetValue<int>());
        Assert.Equal(400302, ocsf["type_uid"]!.GetValue<int>());
    }
}
