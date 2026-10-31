using DnsCap.Service;

namespace DnsCap.Tests;

public class ServiceConfigTests
{
    [Fact]
    public void MissingDeliverySettingsAreRejectedForLiveCapture()
    {
        var options = new CollectorOptions("tshark", "nic", "172.31.19.60", "events.db", 4096,
            "sensor", null, null, null, null);
        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    [Fact]
    public void InvalidQuotaCannotSilentlyUseFallback()
    {
        var values = new Dictionary<string, string?>
        {
            ["DNSCAP_SERVER_IP"] = "172.31.19.60",
            ["DNSCAP_INTERFACE"] = "nic",
            ["DNSCAP_QUEUE_MAX_BYTES"] = "oops"
        };
        Assert.Throws<ArgumentException>(() => CollectorOptions.FromValues(x => values.GetValueOrDefault(x)));
    }
}
