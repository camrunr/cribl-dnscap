using DnsCap.Service;

namespace DnsCap.Tests;

public class LinuxPackagingTests
{
    [Fact]
    public void SystemdUnitUsesPersistentStateAndControlledCapturePrivileges()
    {
        var unit = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../packaging/linux/dnscap.service")));
        Assert.Contains("ExecStart=/opt/dnscap/DnsCap.Service", unit);
        Assert.Contains("Environment=DNSCAP_CONFIG_PATH=/etc/dnscap/collector.conf", unit);
        Assert.Contains("Environment=DNSCAP_QUEUE_PATH=/var/lib/dnscap/events.db", unit);
        Assert.Contains("StateDirectory=dnscap", unit);
        Assert.Contains("ReadOnlyPaths=/etc/dnscap", unit);
        Assert.Contains("User=dnscap", unit);
        Assert.Contains("AmbientCapabilities=CAP_NET_RAW CAP_NET_ADMIN", unit);
        Assert.Contains("NoNewPrivileges=true", unit);
        Assert.Contains("Restart=on-failure", unit);
        Assert.Contains("KillMode=control-group", unit);
        Assert.DoesNotContain("DNSCAP_CRIBL_TOKEN=", unit);
    }

    [Fact]
    public void LinuxInstallerSupportsSingleFilePublishAndIdempotentUpgrades()
    {
        var script = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../packaging/linux/install.sh")));
        Assert.Contains("set -euo pipefail", script);
        Assert.Contains("$publish/DnsCap.Service", script);
        Assert.DoesNotContain("DnsCap.Service.dll", script);
        Assert.Contains("\"$dir_mode\" != 700 && \"$dir_mode\" != 750", script);
        Assert.Contains("\"$conf_mode\" != 600", script);
        Assert.Contains("Config symlinks are not supported", script);
    }
}
