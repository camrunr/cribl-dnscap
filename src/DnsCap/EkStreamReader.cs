using System.Runtime.CompilerServices;

namespace DnsCap;

public static class EkStreamReader
{
    public static async IAsyncEnumerable<DnsEvent> ReadAsync(TextReader reader, string sensor,
        string session, string captureInterface, string serverIp,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null) yield break;
            var evt = DnsNormalizer.Parse(line, sensor, session, captureInterface, serverIp);
            if (evt is not null) yield return evt;
        }
    }
}
