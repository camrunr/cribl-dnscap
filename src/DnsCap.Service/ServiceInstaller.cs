namespace DnsCap.Service;

public sealed record ServiceSpec(string Name, string BinaryPath, IReadOnlyDictionary<string, string> Environment);

public static class ServiceInstaller
{
    public static ServiceSpec BuildSpec(string binaryPath, string configPath, string queuePath,
        string serverIp, string captureInterface, string? dotnetRoot = null)
    {
        var environment = new Dictionary<string, string>
        {
            ["DNSCAP_CONFIG_PATH"] = configPath,
            ["DNSCAP_QUEUE_PATH"] = queuePath,
            ["DNSCAP_SERVER_IP"] = serverIp,
            ["DNSCAP_INTERFACE"] = captureInterface,
            ["DNSCAP_AGGREGATION_MODE"] = "raw"
        };
        if (dotnetRoot is not null) environment["DOTNET_ROOT"] = dotnetRoot;
        return new ServiceSpec("DnsCap", binaryPath, environment);
    }
}
