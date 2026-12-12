using System.Net;
using System.Text;

namespace DnsCap;

public sealed record DnsMessage(int TransactionId, bool IsResponse, int Opcode, int ResponseCode,
    IReadOnlyList<DnsQuestion> Questions, IReadOnlyList<string> Answers);

public static class DnsWireFormat
{
    private const int MaxPointerJumps = 64;

    public static DnsMessage? TryParse(ReadOnlySpan<byte> packet)
    {
        try
        {
            if (packet.Length < 12) return null;
            var transactionId = packet[0] << 8 | packet[1];
            var isResponse = (packet[2] & 0x80) != 0;
            var opcode = (packet[2] >> 3) & 0xF;
            var responseCode = packet[3] & 0xF;
            var questionCount = packet[4] << 8 | packet[5];
            var answerCount = packet[6] << 8 | packet[7];
            var offset = 12;
            var questions = new List<DnsQuestion>(questionCount);
            for (var i = 0; i < questionCount; i++)
            {
                var name = ReadName(packet, ref offset);
                if (name is null || offset + 4 > packet.Length) return null;
                questions.Add(new DnsQuestion(name,
                    packet[offset] << 8 | packet[offset + 1],
                    packet[offset + 2] << 8 | packet[offset + 3]));
                offset += 4;
            }
            var answers = new List<string>();
            for (var i = 0; i < answerCount; i++)
            {
                if (ReadName(packet, ref offset) is null || offset + 10 > packet.Length) return null;
                var type = packet[offset] << 8 | packet[offset + 1];
                var dataLength = packet[offset + 8] << 8 | packet[offset + 9];
                offset += 10;
                if (offset + dataLength > packet.Length) return null;
                var data = packet.Slice(offset, dataLength);
                switch (type)
                {
                    case 1 when dataLength == 4:
                        answers.Add($"{data[0]}.{data[1]}.{data[2]}.{data[3]}");
                        break;
                    case 28 when dataLength == 16:
                        answers.Add(new IPAddress(data).ToString());
                        break;
                    case 5:
                        var target = offset;
                        if (ReadName(packet, ref target) is { } cname) answers.Add(cname);
                        break;
                    case 16:
                        for (var at = 0; at < dataLength;)
                        {
                            var length = data[at++];
                            if (at + length > dataLength) break;
                            answers.Add(Encoding.UTF8.GetString(data.Slice(at, length)));
                            at += length;
                        }
                        break;
                }
                offset += dataLength;
            }
            return new DnsMessage(transactionId, isResponse, opcode, responseCode, questions, answers);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static string? ReadName(ReadOnlySpan<byte> packet, ref int offset)
    {
        var name = new StringBuilder();
        var at = offset;
        var consumed = -1;
        for (var jumps = 0; ; )
        {
            if (at >= packet.Length) return null;
            int length = packet[at];
            if (length == 0)
            {
                if (consumed < 0) consumed = at + 1;
                offset = consumed;
                return name.ToString();
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (at + 1 >= packet.Length || ++jumps > MaxPointerJumps) return null;
                if (consumed < 0) consumed = at + 2;
                at = (length & 0x3F) << 8 | packet[at + 1];
                continue;
            }
            if ((length & 0xC0) != 0 || at + 1 + length > packet.Length || name.Length > 255) return null;
            if (name.Length > 0) name.Append('.');
            name.Append(Encoding.UTF8.GetString(packet.Slice(at + 1, length)));
            at += 1 + length;
        }
    }
}
