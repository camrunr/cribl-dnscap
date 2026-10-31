using System.Text.Json.Serialization;

namespace DnsCap;

public sealed record AggregateEvent(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("record_type")] string RecordType,
    [property: JsonPropertyName("_time")] double Time,
    [property: JsonPropertyName("window_seconds")] int WindowSeconds,
    [property: JsonPropertyName("count")] long Count,
    [property: JsonPropertyName("dimensions")] IReadOnlyDictionary<string, string> Dimensions);

public sealed class WindowAggregator
{
    private static readonly HashSet<string> Supported = ["kind", "query_name", "query_type", "response_code", "client_ip", "server_ip", "transport"];
    private readonly int _seconds;
    private readonly string[] _dimensions;
    private readonly Dictionary<string, (double Window, Dictionary<string, string> Dimensions, long Count)> _groups = new();

    public WindowAggregator(int seconds, IEnumerable<string> dimensions)
    {
        if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        _seconds = seconds;
        _dimensions = dimensions.ToArray();
        if (_dimensions.Any(x => !Supported.Contains(x))) throw new ArgumentException("Unsupported aggregation dimension", nameof(dimensions));
    }

    public IReadOnlyList<AggregateEvent> Add(DnsEvent value)
    {
        var window = Math.Floor(value.Time / _seconds) * _seconds;
        var ready = FlushBefore(window);
        var dimensions = _dimensions.ToDictionary(x => x, x => Value(value, x));
        var key = System.Text.Json.JsonSerializer.Serialize(new { window, dimensions });
        if (_groups.TryGetValue(key, out var existing)) _groups[key] = (window, dimensions, existing.Count + 1);
        else _groups[key] = (window, dimensions, 1);
        return ready;
    }

    public IReadOnlyList<AggregateEvent> FlushBefore(double cutoff)
    {
        var result = new List<AggregateEvent>();
        foreach (var (key, group) in _groups.ToArray())
        {
            if (group.Window + _seconds > cutoff) continue;
            result.Add(new AggregateEvent(1, "aggregate", group.Window, _seconds, group.Count, group.Dimensions));
            _groups.Remove(key);
        }
        return result;
    }

    private static string Value(DnsEvent e, string dimension) => dimension switch
    {
        "kind" => e.Kind,
        "query_name" => e.Questions.FirstOrDefault()?.Name ?? "",
        "query_type" => e.Questions.FirstOrDefault()?.Type.ToString() ?? "",
        "response_code" => e.ResponseCode?.ToString() ?? "",
        "client_ip" => e.Kind == "query" ? e.SourceIp : e.DestinationIp,
        "server_ip" => e.Kind == "query" ? e.DestinationIp : e.SourceIp,
        "transport" => e.Transport,
        _ => throw new ArgumentException("Unsupported dimension")
    };
}
