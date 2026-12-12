using DnsCap.Service;

namespace DnsCap.Tests;

public class CaptureSourceConfigTests
{
    private static Func<string, string?> Env(Dictionary<string, string> values) =>
        key => values.GetValueOrDefault(key);

    private static readonly Dictionary<string, string> Delivery = new()
    {
        ["DNSCAP_CRIBL_URL"] = "https://example.test:20000",
        ["DNSCAP_CRIBL_TOKEN"] = "test-value"
    };

    [Fact]
    public void DefaultsToEtwOnWindowsAndTSharkElsewhere()
    {
        Assert.Equal("etw", CollectorOptions.FromValues(Env(Delivery), isWindows: true).CaptureSource);
        Assert.Equal("tshark", CollectorOptions.FromValues(Env(Delivery), isWindows: false).CaptureSource);
    }

    [Fact]
    public void EnvironmentOverridesPlatformDefault()
    {
        var env = new Dictionary<string, string>(Delivery) { ["DNSCAP_CAPTURE_SOURCE"] = "tshark" };
        Assert.Equal("tshark", CollectorOptions.FromValues(Env(env), isWindows: true).CaptureSource);
    }

    [Fact]
    public void EtwLiveCaptureNeedsNeitherInterfaceNorServerIp()
    {
        var options = CollectorOptions.FromValues(Env(Delivery), isWindows: true);
        Assert.Equal(("", ""), (options.CaptureInterface, options.ServerIp));
        options.Validate();
    }

    [Fact]
    public void TSharkLiveCaptureStillRequiresInterfaceAndServerIp()
    {
        var env = new Dictionary<string, string>(Delivery) { ["DNSCAP_CAPTURE_SOURCE"] = "tshark" };
        var options = CollectorOptions.FromValues(Env(env), isWindows: true);
        Assert.Throws<ArgumentException>(options.Validate);
        options = CollectorOptions.FromValues(Env(new Dictionary<string, string>(env)
        {
            ["DNSCAP_SERVER_IP"] = "172.31.19.60",
            ["DNSCAP_INTERFACE"] = "nic"
        }), isWindows: true);
        options.Validate();
    }

    [Fact]
    public void ReplayStillRequiresServerIpEvenWithEtwDefault()
    {
        var env = new Dictionary<string, string>(Delivery) { ["DNSCAP_REPLAY_PATH"] = "events.ndjson" };
        Assert.Throws<ArgumentException>(CollectorOptions.FromValues(Env(env), isWindows: true).Validate);
    }

    [Fact]
    public void RejectsUnknownCaptureSource()
    {
        var env = new Dictionary<string, string>(Delivery) { ["DNSCAP_CAPTURE_SOURCE"] = "pcap" };
        Assert.Throws<ArgumentException>(CollectorOptions.FromValues(Env(env), isWindows: true).Validate);
    }
}
