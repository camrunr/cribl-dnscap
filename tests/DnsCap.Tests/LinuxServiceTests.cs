using DnsCap.Service;

namespace DnsCap.Tests;

public class LinuxServiceTests
{
    [Fact]
    public void LinuxDefaultsUseProtectedConfigurationAndPersistentQueue()
    {
        var options = CollectorOptions.FromValues(_ => null, isWindows: false);
        Assert.Equal("/etc/dnscap/collector.conf", options.ConfigPath);
        Assert.Equal("/var/lib/dnscap/events.db", options.QueuePath);
        Assert.Equal("tshark", options.TSharkPath);
    }

    [Fact]
    public void RejectsWorldReadableLinuxSecretFile()
    {
        if (OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), "dnscap-config-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.com/cribl/_bulk\nDNSCAP_CRIBL_TOKEN=secret\n");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
            var values = new Dictionary<string, string?> { ["DNSCAP_CONFIG_PATH"] = path };
            Assert.Throws<UnauthorizedAccessException>(() => CollectorOptions.FromValues(values.GetValueOrDefault, isWindows: false));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RejectsInsecureLinuxConfigDirectory()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Path.GetTempPath(), "dnscap-dir-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "collector.conf");
        try
        {
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.com/cribl/_bulk\nDNSCAP_CRIBL_TOKEN=secret\n");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
            var values = new Dictionary<string, string?> { ["DNSCAP_CONFIG_PATH"] = path };
            Assert.Throws<UnauthorizedAccessException>(() => CollectorOptions.FromValues(values.GetValueOrDefault, isWindows: false));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void RejectsSymlinkedLinuxSecretFile()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Path.GetTempPath(), "dnscap-link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var realPath = Path.Combine(dir, "real.conf");
        var linkPath = Path.Combine(dir, "collector.conf");
        try
        {
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.WriteAllText(realPath, "DNSCAP_CRIBL_URL=https://example.com/cribl/_bulk\nDNSCAP_CRIBL_TOKEN=secret\n");
            File.SetUnixFileMode(realPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.CreateSymbolicLink(linkPath, realPath);
            var values = new Dictionary<string, string?> { ["DNSCAP_CONFIG_PATH"] = linkPath };
            Assert.Throws<UnauthorizedAccessException>(() => CollectorOptions.FromValues(values.GetValueOrDefault, isWindows: false));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void LinuxEnvironmentOverridesConfigurationAndQueuePaths()
    {
        var values = new Dictionary<string, string?>
        {
            ["DNSCAP_CONFIG_PATH"] = "/custom/collector.conf",
            ["DNSCAP_QUEUE_PATH"] = "/custom/events.db"
        };
        var options = CollectorOptions.FromValues(values.GetValueOrDefault, isWindows: false);
        Assert.Equal("/custom/collector.conf", options.ConfigPath);
        Assert.Equal("/custom/events.db", options.QueuePath);
    }
}
