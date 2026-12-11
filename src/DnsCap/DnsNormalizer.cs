using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DnsCap;

public sealed record DnsQuestion(string Name, int Type, int Class);
public sealed record DnsEvent(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("event_id")] Guid EventId,
    [property: JsonPropertyName("_time")] double Time,
    [property: JsonPropertyName("sensor_id")] string SensorId,
    [property: JsonPropertyName("capture_session_id")] string CaptureSessionId,
    [property: JsonPropertyName("capture_interface")] string CaptureInterface,
    [property: JsonPropertyName("observation_leg")] string ObservationLeg,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("src_ip")] string SourceIp,
    [property: JsonPropertyName("dst_ip")] string DestinationIp,
    [property: JsonPropertyName("src_port")] int SourcePort,
    [property: JsonPropertyName("dst_port")] int DestinationPort,
    [property: JsonPropertyName("transport")] string Transport,
    [property: JsonPropertyName("transaction_id")] string TransactionId,
    [property: JsonPropertyName("questions")] IReadOnlyList<DnsQuestion> Questions,
    [property: JsonPropertyName("answers")] IReadOnlyList<string> Answers,
    [property: JsonPropertyName("response_code")] int? ResponseCode);

public static class DnsNormalizer
{
    public static DnsEvent? Parse(string line, string sensor, string session, string captureInterface, string serverIp)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var layers = doc.RootElement.TryGetProperty("_source", out var source)
                ? source.GetProperty("layers") : doc.RootElement.GetProperty("layers");
            var flat = !doc.RootElement.TryGetProperty("_source", out _);
            var ek = flat && layers.TryGetProperty("dns", out _);
            var dns = ek ? layers.GetProperty("dns") : flat ? layers : layers.GetProperty("dns");
            var ip = Field(layers, "ip", ek ? "ip_ip_src" : "ip.src") is not null || Field(layers, "ip_src") is not null ? "ip" : "ipv6";
            var src = ek ? Field(layers, ip, $"{ip}_{ip}_src") : flat ? Field(layers, $"{ip}_src") : Field(layers, ip, $"{ip}.src");
            var dst = ek ? Field(layers, ip, $"{ip}_{ip}_dst") : flat ? Field(layers, $"{ip}_dst") : Field(layers, ip, $"{ip}.dst");
            var transport = (ek ? layers.TryGetProperty("udp", out _) : flat ? Field(layers, "udp_srcport") is not null : layers.TryGetProperty("udp", out _)) ? "udp" : "tcp";
            var srcPort = ek ? Field(layers, transport, $"{transport}_{transport}_srcport") : flat ? Field(layers, $"{transport}_srcport") : Field(layers, transport, $"{transport}.srcport");
            var dstPort = ek ? Field(layers, transport, $"{transport}_{transport}_dstport") : flat ? Field(layers, $"{transport}_dstport") : Field(layers, transport, $"{transport}.dstport");
            var response = Field(dns, ek ? "dns_dns_flags_response" : flat ? "dns_flags_response" : "dns.flags.response") is "1" or "True" or "true";
            if (!TryParseInt(Field(dns, ek ? "dns_dns_flags_opcode" : flat ? "dns_flags_opcode" : "dns.flags.opcode"), out var opcode) || opcode != 0 ||
                (response ? src != serverIp || srcPort != "53" : dst != serverIp || dstPort != "53")) return null;
            var timeText = ek ? Field(layers, "frame", "frame_frame_time_epoch") : flat ? Field(layers, "frame_time_epoch") : Field(layers, "frame", "frame.time_epoch");
            if (!(double.TryParse(timeText, NumberStyles.Float, CultureInfo.InvariantCulture, out var time) ||
                (DateTimeOffset.TryParse(timeText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var stamp) &&
                (time = stamp.ToUnixTimeMilliseconds() / 1000.0) > 0)) ||
                !int.TryParse(srcPort, out var sp) || !int.TryParse(dstPort, out var dp)) return null;
            var questions = new List<DnsQuestion>();
            if (dns.TryGetProperty("Queries", out var queryObject) && queryObject.ValueKind == JsonValueKind.Object)
                foreach (var entry in queryObject.EnumerateObject())
                {
                    var q = entry.Value;
                    if (TryParseInt(Field(q, "dns.qry.type"), out var type) &&
                        TryParseInt(Field(q, "dns.qry.class"), out var qclass))
                        questions.Add(new DnsQuestion(Field(q, "dns.qry.name") ?? "", type, qclass));
                }
            else if (dns.TryGetProperty(ek ? "dns_dns_qry_name" : flat ? "dns_qry_name" : "dns.qry.name", out _))
            {
                var names = Values(dns, ek ? "dns_dns_qry_name" : flat ? "dns_qry_name" : "dns.qry.name");
                var types = Values(dns, ek ? "dns_dns_qry_type" : flat ? "dns_qry_type" : "dns.qry.type");
                var classes = Values(dns, ek ? "dns_dns_qry_class" : flat ? "dns_qry_class" : "dns.qry.class");
                for (var i = 0; i < names.Count && i < types.Count && i < classes.Count; i++)
                    if (TryParseInt(types[i], out var type) && TryParseInt(classes[i], out var qclass))
                        questions.Add(new DnsQuestion(names[i], type, qclass));
            }
            var answers = new List<string>();
            if (flat)
                foreach (var key in ek ? new[] { "dns_dns_a", "dns_dns_aaaa", "dns_dns_cname", "dns_dns_txt" } :
                          new[] { "dns_a", "dns_aaaa", "dns_cname", "dns_txt" })
                    answers.AddRange(Values(dns, key));
            else if (dns.TryGetProperty("Answers", out var answerObject))
                foreach (var entry in answerObject.EnumerateObject())
                {
                    var value = Field(entry.Value, "dns.a") ?? Field(entry.Value, "dns.aaaa") ??
                                Field(entry.Value, "dns.cname") ?? Field(entry.Value, "dns.txt");
                    if (value is not null) answers.Add(value);
                }
            int? rcode = TryParseInt(Field(dns, ek ? "dns_dns_flags_rcode" : flat ? "dns_flags_rcode" : "dns.flags.rcode"), out var parsed) ? parsed : null;
            return new DnsEvent(1, Guid.NewGuid(), time, sensor, session, captureInterface, "client",
                response ? "response" : "query", src!, dst!, sp, dp, transport,
                Field(dns, ek ? "dns_dns_id" : flat ? "dns_id" : "dns.id") ?? "", questions, answers, rcode);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> Values(JsonElement parent, string key)
    {
        if (!parent.TryGetProperty(key, out var value)) return [];
        return value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(x => x.ToString()).ToArray()
            : [value.ToString()];
    }
    private static string? Field(JsonElement parent, string obj, string key) =>
        parent.TryGetProperty(obj, out var child) ? Field(child, key) : null;
    private static string? Field(JsonElement parent, string key) =>
        parent.TryGetProperty(key, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString() : null;

    private static bool TryParseInt(string? text, out int value)
    {
        if (text is null) { value = 0; return false; }
        var span = text.AsSpan().Trim();
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(span[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        return int.TryParse(span, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
