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
}
