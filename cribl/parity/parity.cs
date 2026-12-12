#:project ../../src/DnsCap/DnsCap.csproj
using DnsCap;
using System.Text.Json.Nodes;

var events = new List<DnsEvent>();
foreach (var line in File.ReadLines(args[0]))
{
    var evt = DnsNormalizer.Parse(line, "sensor", "session", "nic", "172.31.19.60");
    if (evt is not null) events.Add(evt);
}

DnsEvent Make(string kind, string src, string dst, int sp, int dp, string transport, string tx,
    List<DnsQuestion> qs, List<string> answers, int? rcode) =>
    new(1, Guid.NewGuid(), 1792285243.177, "sensor", "session", "nic", "client", kind,
        src, dst, sp, dp, transport, tx, qs, answers, rcode);

// Edge cases: hex txid, multi-question with exotic type/class, rcode normalization ranges,
// IPv6 (protocol_ver_id), tcp, out-of-range txid, empty txid, TXT answer with a space.
events.Add(Make("response", "172.31.19.60", "172.31.24.89", 53, 54189, "udp", "0x400d",
    [new("a.test", 1, 1), new("b.test", 28, 1), new("c.test", 99, 5)], ["1.2.3.4"], 12));
events.Add(Make("response", "2001:db8::53", "2001:db8::9", 53, 5353, "tcp", "",
    [new("v6.test", 28, 1)], [], 3841));
events.Add(Make("response", "172.31.19.60", "172.31.24.89", 53, 54189, "udp", "65536",
    [new("big.test", 255, 3)], ["cname.example.test"], 23));
events.Add(Make("response", "172.31.19.60", "172.31.24.89", 53, 54189, "udp", "7",
    [new("txt.test", 16, 4)], ["hello world v=1"], 65535));
events.Add(Make("query", "172.31.24.89", "172.31.19.60", 54189, 53, "tcp", "16397",
    [new("q.test", 12, 1)], [], null));
events.Add(Make("response", "172.31.19.60", "172.31.24.89", 53, 54189, "udp", "1",
    [new("nx.test", 6, 1)], [], 3));

const long sent = 1792285900;
foreach (var (evt, index) in events.Select((e, i) => (e, i)))
{
    // The queued raw wrapper after HttpBatchSender.StampAtSend, i.e. what Cribl ingests:
    // _time keeps the capture time; the send attempt is stamped in transmit_time (ms).
    var wrapper = new JsonObject
    {
        ["_time"] = evt.Time,
        ["transmit_time"] = sent * 1000,
        ["sensor_id"] = evt.SensorId,
        ["capture_session_id"] = evt.CaptureSessionId,
        ["capture_interface"] = evt.CaptureInterface,
        ["_raw"] = RawDnsText.Format(evt)
    };
    if (index == 0)
    {
        // Pre-transmit_time wrapper shape (agents not yet upgraded): _time was send time.
        wrapper.Remove("transmit_time");
        wrapper["_time"] = sent;
        wrapper["capture_time"] = evt.Time;
    }
    var expected = OcsfDnsActivity.Map(evt);
    ((JsonObject)expected["metadata"]!)["transmit_time"] = sent * 1000;
    Console.WriteLine(new JsonObject { ["wrapper"] = wrapper, ["expected"] = expected }.ToJsonString());
}
