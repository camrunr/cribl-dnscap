using DnsCap;

namespace DnsCap.Service;

public sealed record CriblFileSettings(string Url, string Token);

public static class CollectorConfigFile
{
    public static CriblFileSettings Read(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var split = line.IndexOf('=');
            if (split <= 0) throw new FormatException("Invalid collector configuration line");
            var key = line[..split].Trim();
            if (key is not ("DNSCAP_CRIBL_URL" or "DNSCAP_CRIBL_TOKEN") ||
                !values.TryAdd(key, line[(split + 1)..].Trim()))
                throw new FormatException("Unknown or duplicate collector configuration key");
        }
        if (!values.TryGetValue("DNSCAP_CRIBL_URL", out var url) ||
            !values.TryGetValue("DNSCAP_CRIBL_TOKEN", out var token))
            throw new FormatException("Both Cribl URL and token are required");
        _ = DeliverySettings.FromValues(url, token);
        return new CriblFileSettings(url, token);
    }
}
