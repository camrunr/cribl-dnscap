using DnsCap;

namespace DnsCap.Tests;

public class TSharkCommandTests
{
    [Fact]
    public void UsesExplicitInterfaceNoNameResolutionAndLineJson()
    {
        var args = TSharkCommand.Arguments("\\Device\\NPF_{ABC}");
        Assert.Equal(["-i", "\\Device\\NPF_{ABC}", "-n", "-l", "-f", "port 53", "-T", "ek"], args);
    }
}
