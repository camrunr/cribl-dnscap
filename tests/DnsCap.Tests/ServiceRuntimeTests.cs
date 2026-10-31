using DnsCap.Service;

namespace DnsCap.Tests;

public class ServiceRuntimeTests
{
    [Fact]
    public void InstallerProvidesPrivateDotnetRuntimeLocationForWindowsService()
    {
        var spec = ServiceInstaller.BuildSpec(@"C:\Program Files\DnsCap\DnsCap.Service.exe", @"C:\dnscap.txt",
            @"C:\ProgramData\DnsCap\events.db", "172.31.19.60", @"\Device\NPF_{ABC}",
            @"C:\dnscap-tools\dotnet");
        Assert.Equal(@"C:\dnscap-tools\dotnet", spec.Environment["DOTNET_ROOT"]);
        Assert.DoesNotContain("DNSCAP_CRIBL_TOKEN", spec.Environment.Keys);
    }
}
