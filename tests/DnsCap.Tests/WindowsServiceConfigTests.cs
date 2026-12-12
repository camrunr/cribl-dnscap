using DnsCap.Service;

namespace DnsCap.Tests;

public class WindowsServiceConfigTests
{
    [Fact]
    public void WindowsServiceUsesExpectedPathsAndCanBeConfiguredWithoutTokenInServiceArguments()
    {
        var spec = ServiceInstaller.BuildSpec(@"C:\dnscap\DnsCap.Service.exe", @"C:\dnscap.txt",
            @"C:\ProgramData\DnsCap\events.db", "172.31.19.60", @"\Device\NPF_{ABC}");
        Assert.Equal("DnsCap", spec.Name);
        Assert.Equal(@"C:\dnscap\DnsCap.Service.exe", spec.BinaryPath);
        Assert.DoesNotContain("TOKEN", spec.BinaryPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DNSCAP_QUEUE_PATH", spec.Environment.Keys);
        Assert.Equal(@"C:\dnscap.txt", spec.Environment["DNSCAP_CONFIG_PATH"]);
    }

    [Fact]
    public void WindowsDefaultsUseProgramDataForConfigAndQueue()
    {
        var options = CollectorOptions.FromValues(_ => null, isWindows: true);
        Assert.Equal(@"C:\ProgramData\DnsCap\collector.conf", options.ConfigPath);
        Assert.Equal(@"C:\ProgramData\DnsCap\events.db", options.QueuePath);
        Assert.Equal(@"C:\Program Files\Wireshark\tshark.exe", options.TSharkPath);
    }

    [Fact]
    public void WindowsInstallerAvoidsLabDefaultsAndHardensAcls()
    {
        var script = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../packaging/install-service.ps1")));
        Assert.DoesNotContain(@"C:\dnscap-tools\dotnet", script);
        Assert.DoesNotContain(@"C:\dnscap.txt", script);
        Assert.Contains(@"C:\ProgramData\DnsCap\collector.conf", script);
        Assert.Contains("[string]$DotnetRoot = ''", script);
        Assert.Contains("icacls.exe", script);
        Assert.Contains("*S-1-5-18", script);
        Assert.Contains("*S-1-5-32-544", script);
        Assert.Contains("ReparsePoint", script);
    }

    [Fact]
    public void WindowsInstallerDefaultsToEtwAndOnlyDemandsPacketCaptureToolingForTShark()
    {
        var script = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../packaging/install-service.ps1")));
        Assert.Contains("[ValidateSet('etw', 'tshark')][string]$CaptureSource = 'etw'", script);
        Assert.Contains("DNSCAP_CAPTURE_SOURCE", script);
        Assert.Contains("$CaptureSource -eq 'tshark'", script);
        Assert.Contains("Microsoft-Windows-DNSServer", script);
    }
}
