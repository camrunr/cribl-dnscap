using DnsCap.Service;

namespace DnsCap.Tests;

public class CollectorConfigFileTests
{
    [Fact]
    public void ReadsNamedUrlAndTokenWithoutEchoingEither()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-config-{Guid.NewGuid()}.txt");
        try
        {
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=test-value\n");
            var settings = CollectorConfigFile.Read(path);
            Assert.Equal("https://example.test:20000", settings.Url);
            Assert.Equal("test-value", settings.Token);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ReadsOptionalOutputFormatAndRejectsUnknownValues()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-config-{Guid.NewGuid()}.txt");
        try
        {
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=test-value\nDNSCAP_OUTPUT_FORMAT=raw\n");
            Assert.Equal("raw", CollectorConfigFile.Read(path).OutputFormat);
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=test-value\n");
            Assert.Null(CollectorConfigFile.Read(path).OutputFormat);
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=test-value\nDNSCAP_OUTPUT_FORMAT=xml\n");
            Assert.Throws<FormatException>(() => CollectorConfigFile.Read(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ReadsOptionalCaptureSourceAndRejectsUnknownValues()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-config-{Guid.NewGuid()}.txt");
        try
        {
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=test-value\nDNSCAP_CAPTURE_SOURCE=etw\n");
            Assert.Equal("etw", CollectorConfigFile.Read(path).CaptureSource);
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=test-value\n");
            Assert.Null(CollectorConfigFile.Read(path).CaptureSource);
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test:20000\nDNSCAP_CRIBL_TOKEN=test-value\nDNSCAP_CAPTURE_SOURCE=pcap\n");
            Assert.Throws<FormatException>(() => CollectorConfigFile.Read(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RejectsDuplicateOrIncompleteKeys()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dnscap-config-{Guid.NewGuid()}.txt");
        try
        {
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test\nDNSCAP_CRIBL_TOKEN=one\nDNSCAP_CRIBL_TOKEN=two\n");
            Assert.Throws<FormatException>(() => CollectorConfigFile.Read(path));
            File.WriteAllText(path, "DNSCAP_CRIBL_URL=https://example.test\n");
            Assert.Throws<FormatException>(() => CollectorConfigFile.Read(path));
        }
        finally { File.Delete(path); }
    }
}
