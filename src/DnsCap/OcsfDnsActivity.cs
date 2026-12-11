using System.Globalization;
using System.Text.Json.Nodes;

namespace DnsCap;

public static class OcsfDnsActivity
{
    private static readonly string[] RcodeNames =
        ["NoError", "FormError", "ServError", "NXDomain", "NotImp", "Refused", "YXDomain", "YXRRSet", "NXRRSet", "NotAuth", "NotZone", "DSOTYPENI"];

    public static JsonObject Map(DnsEvent value)
    {
        if (value.Questions.Count == 0 || string.IsNullOrWhiteSpace(value.Questions[0].Name))
            throw new ArgumentException("DNS Activity requires a query hostname", nameof(value));
        var response = value.Kind switch
        {
            "query" => false,
            "response" => true,
            _ => throw new ArgumentException("Only DNS query and response activities are supported", nameof(value))
        };
        var clientIp = response ? value.DestinationIp : value.SourceIp;
        var serverIp = response ? value.SourceIp : value.DestinationIp;
        var clientPort = response ? value.DestinationPort : value.SourcePort;
        var serverPort = response ? value.SourcePort : value.DestinationPort;
        var question = value.Questions[0];
        var query = new JsonObject
        {
            ["hostname"] = question.Name,
            ["opcode_id"] = 0,
            ["type"] = TypeName(question.Type),
            ["class"] = ClassName(question.Class)
        };
        if (TryParseUShort(value.TransactionId, out var packetUid)) query["packet_uid"] = packetUid;
        var doc = new JsonObject
        {
            ["activity_id"] = response ? 2 : 1,
            ["category_uid"] = 4,
            ["class_uid"] = 4003,
            ["type_uid"] = response ? 400302 : 400301,
            ["severity_id"] = 1,
            ["time"] = (long)Math.Round(value.Time * 1000, MidpointRounding.AwayFromZero),
            [response ? "response_time" : "query_time"] = (long)Math.Round(value.Time * 1000, MidpointRounding.AwayFromZero),
            ["metadata"] = new JsonObject
            {
                ["version"] = "1.8.0",
                ["uid"] = value.EventId.ToString("D"),
                ["product"] = new JsonObject { ["name"] = "DnsCap", ["uid"] = value.SensorId, ["vendor_name"] = "Cribl" }
            },
            ["src_endpoint"] = new JsonObject { ["ip"] = clientIp, ["port"] = clientPort },
            ["dst_endpoint"] = new JsonObject { ["ip"] = serverIp, ["port"] = serverPort },
            ["connection_info"] = new JsonObject
            {
                ["direction_id"] = 0,
                ["protocol_name"] = value.Transport,
                ["protocol_num"] = value.Transport == "udp" ? 17 : 6,
                ["protocol_ver_id"] = clientIp.Contains(':') ? 6 : 4
            },
            ["app_protocol_name"] = "dns",
            ["query"] = query,
            ["unmapped"] = new JsonObject
            {
                ["observation_leg"] = value.ObservationLeg,
                ["dns_transaction_id"] = value.TransactionId,
                ["capture_interface"] = value.CaptureInterface,
                ["capture_session_id"] = value.CaptureSessionId,
                ["question_count"] = value.Questions.Count
            }
        };
        if (value.Questions.Count > 1)
        {
            var extra = new JsonArray();
            foreach (var q in value.Questions.Skip(1)) extra.Add(new JsonObject { ["name"] = q.Name, ["type_id"] = q.Type, ["class_id"] = q.Class });
            ((JsonObject)doc["unmapped"]!)["additional_questions"] = extra;
        }
        if (response)
        {
            var answers = new JsonArray();
            foreach (var answer in value.Answers) answers.Add(new JsonObject { ["rdata"] = answer });
            doc["answers"] = answers;
            if (value.ResponseCode is int rcode)
            {
                var normalized = rcode < 0 || rcode > 65535 ? 99 :
                    rcode <= 11 || rcode is >= 16 and <= 23 ? rcode :
                    rcode is >= 3841 and <= 4095 or 65535 ? 25 : 24;
                doc["rcode_id"] = normalized;
                doc["rcode"] = normalized switch
                {
                    >= 0 and <= 11 => RcodeNames[normalized],
                    24 => "Unassigned", 25 => "Reserved",
                    _ => normalized switch { 16 => "BADSIG_VERS", 17 => "BADKEY", 18 => "BADTIME", 19 => "BADMODE", 20 => "BADNAME", 21 => "BADALG", 22 => "BADTRUNC", 23 => "BADCOOKIE", _ => "Other" }
                };
                if (normalized != rcode) ((JsonObject)doc["unmapped"]!)["dns_rcode_numeric"] = rcode;
            }
        }
        return doc;
    }

    private static string TypeName(int type) => type switch
    {
        1 => "A", 2 => "NS", 5 => "CNAME", 6 => "SOA", 12 => "PTR", 15 => "MX", 16 => "TXT", 28 => "AAAA", 33 => "SRV", 41 => "OPT", 255 => "ANY", _ => "TYPE" + type
    };
    private static string ClassName(int type) => type switch { 1 => "IN", 3 => "CH", 4 => "HS", _ => "CLASS" + type };

    private static bool TryParseUShort(string? text, out ushort value)
    {
        if (text is null) { value = 0; return false; }
        var span = text.AsSpan().Trim();
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ushort.TryParse(span[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        return ushort.TryParse(span, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
