using System.Globalization;

namespace DnsCap;

/// <summary>
/// Maps Microsoft-Windows-DNSServer analytic events onto <see cref="DnsEvent"/>:
/// 256 QUERY_RECEIVED, 257 RESPONSE_SUCCESS, and 258 RESPONSE_FAILURE cover the
/// client-facing leg that the packet-capture path observes with a "port 53" filter.
/// </summary>
public static class DnsServerEtwEvents
{
    public const string ProviderName = "Microsoft-Windows-DNSServer";
    public static readonly Guid ProviderGuid = new("EB79061A-A566-4698-9119-3ED2807060E7");
    public const ulong Keywords = 0x7; // QUERY_RECEIVED | RESPONSE_SUCCESS | RESPONSE_FAILURE

    public static DnsEvent? Map(int eventId, double time, Func<string, object?> payload,
        string sensor, string session, string captureInterface)
    {
        var isQuery = eventId == 256;
        if (!isQuery && eventId is not (257 or 258)) return null;
        var serverIp = Text(payload("InterfaceIP"));
        var remoteIp = Text(payload(isQuery ? "Source" : "Destination"));
        if (serverIp is null || remoteIp is null || !TryNumber(payload("Port"), out var remotePort)) return null;
        var transport = TryNumber(payload("TCP"), out var tcp) && tcp != 0 ? "tcp" : "udp";
        var transactionId = TryNumber(payload("XID"), out var xid) ? xid.ToString(CultureInfo.InvariantCulture) : "";
        int? responseCode = !isQuery && TryNumber(payload("RCODE"), out var rcode) ? rcode : null;
        var message = Bytes(payload("PacketData")) is { } packet ? DnsWireFormat.TryParse(packet) : null;
        if (message is not null && message.Opcode != 0) return null;
        var questions = message?.Questions;
        if (questions is not { Count: > 0 })
        {
            var name = Text(payload("QNAME"));
            questions = name is not null && TryNumber(payload("QTYPE"), out var qtype)
                ? [new DnsQuestion(TrimTrailingDot(name), qtype, 1)] : [];
        }
        return new DnsEvent(1, Guid.NewGuid(), time, sensor, session, captureInterface, "client",
            isQuery ? "query" : "response",
            isQuery ? remoteIp : serverIp, isQuery ? serverIp : remoteIp,
            isQuery ? remotePort : 53, isQuery ? 53 : remotePort,
            transport, transactionId, questions,
            isQuery ? [] : message?.Answers ?? [],
            responseCode ?? (!isQuery ? message?.ResponseCode : null));
    }

    private static string TrimTrailingDot(string name) =>
        name.Length > 1 && name.EndsWith('.') ? name[..^1] : name;

    private static string? Text(object? value) =>
        value switch { null => null, string text => text, _ => value.ToString() };

    private static bool TryNumber(object? value, out int number)
    {
        switch (value)
        {
            case int n: number = n; return true;
            case uint n: number = unchecked((int)n); return true;
            case ushort n: number = n; return true;
            case short n: number = n; return true;
            case byte n: number = n; return true;
            case long n: number = unchecked((int)n); return true;
            case string text: return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
            case bool flag: number = flag ? 1 : 0; return true;
            default: number = 0; return false;
        }
    }

    private static byte[]? Bytes(object? value)
    {
        if (value is byte[] bytes) return bytes;
        if (value is not string text) return null;
        var span = text.AsSpan().Trim();
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) span = span[2..];
        if (span.Length == 0 || span.Length % 2 != 0) return null;
        var result = new byte[span.Length / 2];
        for (var i = 0; i < result.Length; i++)
            if (!byte.TryParse(span.Slice(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result[i]))
                return null;
        return result;
    }
}
