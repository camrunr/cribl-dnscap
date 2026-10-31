namespace DnsCap;

public static class TSharkCommand
{
    public static string[] Arguments(string captureInterface)
    {
        if (string.IsNullOrWhiteSpace(captureInterface)) throw new ArgumentException("Explicit capture interface is required", nameof(captureInterface));
        return ["-i", captureInterface, "-n", "-l", "-f", "port 53", "-T", "ek"];
    }
}
