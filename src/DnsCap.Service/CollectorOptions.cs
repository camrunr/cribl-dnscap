using DnsCap;

namespace DnsCap.Service;
public sealed record CollectorOptions(
    string TSharkPath, string CaptureInterface, string ServerIp, string QueuePath,
    long QueueMaxBytes, string SensorId, string? ReplayPath,
    string? CriblUrl, string? CriblToken, string? AggregationMode)
{
    public string? ConfigPath { get; init; }
    public string OutputFormat { get; init; } = "ocsf";
    public string CaptureSource { get; init; } = OperatingSystem.IsWindows() ? "etw" : "tshark";
    public int BatchMaxEvents { get; init; } = 1000;
    public int BatchMaxBytes { get; init; } = 1_000_000;
    public static CollectorOptions FromEnvironment() => FromValues(Environment.GetEnvironmentVariable);
    public static CollectorOptions FromValues(Func<string, string?> getVariable, bool? isWindows = null)
    {
        string? Get(string key) => getVariable("DNSCAP_" + key);
        var windows = isWindows ?? OperatingSystem.IsWindows();
        var configPath = Get("CONFIG_PATH") ?? (windows ? @"C:\ProgramData\DnsCap\collector.conf" : "/etc/dnscap/collector.conf");
        if (!windows && !OperatingSystem.IsWindows() && File.Exists(configPath))
        {
            if (new FileInfo(configPath).LinkTarget is not null ||
                new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(configPath))!).LinkTarget is not null)
                throw new UnauthorizedAccessException("Linux collector config must not use symlinks");
            var mode = File.GetUnixFileMode(configPath);
            var directoryMode = File.GetUnixFileMode(Path.GetDirectoryName(Path.GetFullPath(configPath))!);
            if ((mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                         UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0 ||
                (directoryMode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
                throw new UnauthorizedAccessException("Linux collector config or its directory has unsafe permissions");
        }
        var file = File.Exists(configPath) ? CollectorConfigFile.Read(configPath) : null;
        var quotaText = Get("QUEUE_MAX_BYTES");
        if (quotaText is not null && (!long.TryParse(quotaText, out var parsedQuota) || parsedQuota <= 0))
            throw new ArgumentException("DNSCAP_QUEUE_MAX_BYTES must be a positive integer");
        int ParsePositiveInt(string key, int fallback)
        {
            var text = Get(key);
            if (text is null) return fallback;
            if (!int.TryParse(text, out var parsed) || parsed <= 0)
                throw new ArgumentException($"DNSCAP_{key} must be a positive integer");
            return parsed;
        }
        return new CollectorOptions(
            Get("TSHARK_PATH") ?? (windows ? @"C:\Program Files\Wireshark\tshark.exe" : "tshark"),
            Get("INTERFACE") ?? "",
            Get("SERVER_IP") ?? "",
            Get("QUEUE_PATH") ?? (windows ? @"C:\ProgramData\DnsCap\events.db" : "/var/lib/dnscap/events.db"),
            quotaText is null ? 100_000_000 : long.Parse(quotaText),
            Get("SENSOR_ID") ?? Environment.MachineName,
            Get("REPLAY_PATH"), Get("CRIBL_URL") ?? file?.Url, Get("CRIBL_TOKEN") ?? file?.Token, Get("AGGREGATION_MODE"))
            { ConfigPath = configPath, OutputFormat = Get("OUTPUT_FORMAT") ?? file?.OutputFormat ?? "ocsf",
              CaptureSource = Get("CAPTURE_SOURCE") ?? file?.CaptureSource ?? (windows ? "etw" : "tshark"),
              BatchMaxEvents = ParsePositiveInt("BATCH_MAX_EVENTS", 1000),
              BatchMaxBytes = ParsePositiveInt("BATCH_MAX_BYTES", 1_000_000) };
    }

    public void Validate()
    {
        if (CaptureSource is not ("etw" or "tshark"))
            throw new ArgumentException("DNSCAP_CAPTURE_SOURCE must be 'etw' or 'tshark'");
        if ((CaptureSource == "tshark" || ReplayPath is not null) &&
            (string.IsNullOrWhiteSpace(ServerIp) || !System.Net.IPAddress.TryParse(ServerIp, out _)))
            throw new ArgumentException("DNSCAP_SERVER_IP must be a valid IP address");
        if (CaptureSource == "tshark" && string.IsNullOrWhiteSpace(CaptureInterface) && ReplayPath is null)
            throw new ArgumentException("DNSCAP_INTERFACE must be an explicit capture interface");
        if (QueueMaxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(QueueMaxBytes));
        if (BatchMaxEvents <= 0) throw new ArgumentOutOfRangeException(nameof(BatchMaxEvents));
        if (BatchMaxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(BatchMaxBytes));
        if (string.IsNullOrWhiteSpace(QueuePath)) throw new ArgumentException("Queue path required");
        if (CriblUrl is null || CriblToken is null)
        {
            if (ReplayPath is null) throw new ArgumentException("Live capture requires DNSCAP_CRIBL_URL and DNSCAP_CRIBL_TOKEN");
            if (CriblUrl is not null || CriblToken is not null)
                throw new ArgumentException("Both Cribl URL and token are required");
        }
        else _ = DeliverySettings.FromValues(CriblUrl, CriblToken);
        if (AggregationMode is not null && AggregationMode != "raw")
            throw new ArgumentException("Only raw mode is supported until aggregate windows are durable");
        if (OutputFormat is not ("ocsf" or "raw"))
            throw new ArgumentException("DNSCAP_OUTPUT_FORMAT must be 'ocsf' or 'raw'");
    }
}
