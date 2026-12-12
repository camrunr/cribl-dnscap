using DnsCap;

namespace DnsCap.Tests;

public class DnsWireFormatTests
{
    internal static byte[] Name(string name) =>
        name.Length == 0 ? [0]
        : [.. name.Split('.').SelectMany(label => (byte[])[(byte)label.Length, .. System.Text.Encoding.ASCII.GetBytes(label)]), 0];

    internal static byte[] Header(int id, bool response, int opcode, int rcode, int questions, int answers) =>
    [
        (byte)(id >> 8), (byte)id,
        (byte)((response ? 0x80 : 0) | (opcode << 3)), (byte)rcode,
        (byte)(questions >> 8), (byte)questions, (byte)(answers >> 8), (byte)answers, 0, 0, 0, 0
    ];

    internal static byte[] Question(string name, int type, int klass) =>
        [.. Name(name), (byte)(type >> 8), (byte)type, (byte)(klass >> 8), (byte)klass];

    internal static byte[] Answer(byte[] name, int type, byte[] rdata) =>
        [.. name, (byte)(type >> 8), (byte)type, 0, 1, 0, 0, 0, 60, (byte)(rdata.Length >> 8), (byte)rdata.Length, .. rdata];

    [Fact]
    public void ParsesQueryQuestions()
    {
        byte[] packet = [.. Header(0x400d, false, 0, 0, 1, 0), .. Question("dns.collector.test", 1, 1)];
        var message = DnsWireFormat.TryParse(packet);
        Assert.NotNull(message);
        Assert.Equal(0x400d, message.TransactionId);
        Assert.False(message.IsResponse);
        Assert.Equal(0, message.Opcode);
        Assert.Equal(new DnsQuestion("dns.collector.test", 1, 1), Assert.Single(message.Questions));
        Assert.Empty(message.Answers);
    }

    [Fact]
    public void ParsesResponseAnswersWithCompressionPointers()
    {
        byte[] pointerToQuestionName = [0xC0, 0x0C];
        byte[] packet =
        [
            .. Header(7, true, 0, 0, 1, 4),
            .. Question("example.test", 255, 1),
            .. Answer(pointerToQuestionName, 1, [172, 31, 19, 60]),
            .. Answer(pointerToQuestionName, 28, System.Net.IPAddress.Parse("2001:db8::53").GetAddressBytes()),
            .. Answer(pointerToQuestionName, 5, [5, (byte)'a', (byte)'l', (byte)'i', (byte)'a', (byte)'s', 0xC0, 0x14]),
            .. Answer(pointerToQuestionName, 16, [5, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', 2, (byte)'h', (byte)'i'])
        ];
        var message = DnsWireFormat.TryParse(packet);
        Assert.NotNull(message);
        Assert.True(message.IsResponse);
        Assert.Equal(["172.31.19.60", "2001:db8::53", "alias.test", "hello", "hi"], message.Answers);
    }

    [Fact]
    public void ReportsResponseCodeAndOpcode()
    {
        var refused = DnsWireFormat.TryParse([.. Header(1, true, 0, 5, 0, 0)]);
        Assert.NotNull(refused);
        Assert.Equal(5, refused.ResponseCode);
        var update = DnsWireFormat.TryParse([.. Header(1, false, 5, 0, 0, 0)]);
        Assert.NotNull(update);
        Assert.Equal(5, update.Opcode);
    }

    [Fact]
    public void SkipsUnsupportedAnswerTypesButKeepsSupportedOnes()
    {
        byte[] packet =
        [
            .. Header(2, true, 0, 0, 1, 2),
            .. Question("example.test", 1, 1),
            .. Answer([0xC0, 0x0C], 46, [1, 2, 3, 4]),
            .. Answer([0xC0, 0x0C], 1, [192, 0, 2, 1])
        ];
        var message = DnsWireFormat.TryParse(packet);
        Assert.NotNull(message);
        Assert.Equal(["192.0.2.1"], message.Answers);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3 })]
    public void RejectsTruncatedPackets(byte[] packet) => Assert.Null(DnsWireFormat.TryParse(packet));

    [Fact]
    public void RejectsPacketsLyingAboutCounts()
    {
        byte[] packet = [.. Header(3, false, 0, 0, 4, 0), .. Question("example.test", 1, 1)];
        Assert.Null(DnsWireFormat.TryParse(packet));
    }

    [Fact]
    public void RejectsCompressionPointerLoops()
    {
        byte[] loopingName = [0xC0, 0x0C, 0, 1, 0, 1];
        byte[] packet = [.. Header(4, false, 0, 0, 1, 0), .. loopingName];
        Assert.Null(DnsWireFormat.TryParse(packet));
    }
}
