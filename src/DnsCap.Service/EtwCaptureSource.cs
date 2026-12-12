using DnsCap;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;
using System.Runtime.Versioning;
using System.Threading.Channels;

namespace DnsCap.Service;

[SupportedOSPlatform("windows")]
public static class EtwCaptureSource
{
    public const string SessionName = "DnsCap-DnsServer";

    public static IAsyncEnumerable<DnsEvent> ReadAsync(string sensorId, string captureSessionId,
        string captureInterface, Action<string> onDiagnostic, CancellationToken token)
    {
        var channel = Channel.CreateBounded<DnsEvent>(new BoundedChannelOptions(8192)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = true
        });
        var thread = new Thread(() =>
        {
            try
            {
                using var session = new TraceEventSession(SessionName) { StopOnDispose = true };
                using var stop = token.Register(session.Dispose);
                session.EnableProvider(DnsServerEtwEvents.ProviderGuid, TraceEventLevel.Informational, DnsServerEtwEvents.Keywords);
                // The DNS server provider registers an OS manifest, so events arrive through TDH, not the dynamic (self-describing) parser.
                var parser = new RegisteredTraceEventParser(session.Source);
                parser.All += data =>
                {
                    var evt = DnsServerEtwEvents.Map((int)data.ID, ToEpochSeconds(data.TimeStamp),
                        data.PayloadByName, sensorId, captureSessionId, captureInterface);
                    if (evt is not null && !channel.Writer.TryWrite(evt))
                        onDiagnostic("event dropped: capture channel full");
                };
                session.Source.Process();
                channel.Writer.TryComplete();
            }
            catch (Exception ex)
            {
                channel.Writer.TryComplete(token.IsCancellationRequested ? null : ex);
            }
        })
        { IsBackground = true, Name = "dnscap-etw" };
        thread.Start();
        return channel.Reader.ReadAllAsync(token);
    }

    private static double ToEpochSeconds(DateTime timestamp) =>
        new DateTimeOffset(timestamp.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds() / 1000.0;
}
