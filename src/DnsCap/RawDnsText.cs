using System.Globalization;
using System.Text;

namespace DnsCap;

public static class RawDnsText
{
    public static string Format(DnsEvent value)
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(value.Time * 1000, MidpointRounding.AwayFromZero));
        var line = new StringBuilder();
        line.Append(time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        line.Append(' ').Append(value.Kind);
        line.Append(' ').Append(value.Transport);
        line.Append(' ').Append(value.SourceIp).Append(':').Append(value.SourcePort);
        line.Append(" -> ").Append(value.DestinationIp).Append(':').Append(value.DestinationPort);
        line.Append(" txid=").Append(value.TransactionId.Length == 0 ? "-" : Clean(value.TransactionId));
        line.Append(' ').Append(value.Questions.Count == 0 ? "-" :
            string.Join(";", value.Questions.Select(q => $"{Clean(q.Name)} {ClassName(q.Class)} {TypeName(q.Type)}")));
        if (value.Kind == "response")
        {
            if (value.ResponseCode is int rcode) line.Append(" rcode=").Append(rcode);
            if (value.Answers.Count > 0)
                line.Append(" answers=").Append(string.Join(",", value.Answers.Select(Clean)));
        }
        return line.ToString();
    }

    private static string Clean(string text)
    {
        if (!text.Any(char.IsControl)) return text;
        var builder = new StringBuilder(text.Length);
        foreach (var c in text) builder.Append(char.IsControl(c) ? ' ' : c);
        return builder.ToString();
    }

    private static string TypeName(int type) => type switch
    {
        1 => "A", 2 => "NS", 5 => "CNAME", 6 => "SOA", 12 => "PTR", 15 => "MX", 16 => "TXT", 28 => "AAAA", 33 => "SRV", 41 => "OPT", 255 => "ANY", _ => "TYPE" + type
    };
    private static string ClassName(int type) => type switch { 1 => "IN", 3 => "CH", 4 => "HS", _ => "CLASS" + type };
}
