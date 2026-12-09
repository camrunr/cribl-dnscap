using DnsCap.Service;

namespace DnsCap.Tests;

public class ConfigFileIntegrationTests
{
    [Fact]
    public void LoadsFileWhenPresentAndPreservesExplicitEnvironmentOverrides()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-config-{Guid.NewGuid()}.txt");
        try
        {
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=placeholder\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var values = new Dictionary<string, string?>
            {
                ["DNSCAP_CONFIG_PATH"] = path, ["DNSCAP_CRIBL_URL"] = null,
                ["DNSCAP_CRIBL_TOKEN"] = null, ["DNSCAP_SERVER_IP"] = "172.31.19.60",
                ["DNSCAP_INTERFACE"] = "nic"
            };
            var options = CollectorOptions.FromValues(key => values.GetValueOrDefault(key));
            Assert.Equal("https://example.test:20000", options.CriblUrl);
            Assert.Equal("placeholder", options.CriblToken);
            values["DNSCAP_CRIBL_TOKEN"] = "override";
            Assert.Equal("override", CollectorOptions.FromValues(key => values.GetValueOrDefault(key)).CriblToken);
        }
        finally { File.Delete(path); }
    }
}
