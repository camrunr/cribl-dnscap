using DnsCap;

namespace DnsCap.Tests;

public class DeliverySettingsTests
{
    [Fact]
    public void ReadsEndpointAndBearerTokenFromEnvironment()
    {
        var settings = DeliverySettings.FromValues(
            "https://default.raze.jovial-chandrasekhar.cribl.cloud:20000",
            "test-token-placeholder");
        Assert.Equal("https://default.raze.jovial-chandrasekhar.cribl.cloud:20000/cribl/_bulk", settings.Endpoint.AbsoluteUri);
        Assert.Equal("Bearer test-token-placeholder", settings.Authorization);
    }

    [Fact]
    public void RequiresHttpsAndToken()
    {
        Assert.Throws<ArgumentException>(() => DeliverySettings.FromValues("http://example.test:20000", "token"));
        Assert.Throws<ArgumentException>(() => DeliverySettings.FromValues("https://example.test:20000", ""));
    }
}
