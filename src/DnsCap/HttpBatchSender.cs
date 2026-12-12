using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DnsCap;

public sealed class HttpBatchSender
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly string _authorization;
    private readonly Func<DateTimeOffset> _utcNow;

    public HttpBatchSender(HttpClient http, Uri endpoint, string authorization, Func<DateTimeOffset>? utcNow = null)
    {
        if (endpoint.Scheme != Uri.UriSchemeHttps) throw new ArgumentException("HTTPS is required", nameof(endpoint));
        _http = http;
        _endpoint = endpoint;
        _authorization = authorization;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    private static string StampAtSend(string json, long sentEpochSeconds)
    {
        var record = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Queued event must be a JSON object");
        if (record.TryGetPropertyValue("metadata", out var metadata) && metadata is JsonObject metadataObject &&
            metadataObject["version"]?.GetValue<string>() == "1.8.0")
        {
            metadataObject["transmit_time"] = sentEpochSeconds * 1000;
        }
        else if (record.ContainsKey("_raw"))
        {
            // Raw wrappers keep _time as the event (capture) time in epoch seconds;
            // the send attempt is stamped separately in epoch milliseconds.
            record["transmit_time"] = sentEpochSeconds * 1000;
        }
        else
        {
            if (record.TryGetPropertyValue("_time", out var captureTime) && captureTime is not null)
                record["capture_time"] = captureTime.DeepClone();
            record["_time"] = sentEpochSeconds;
        }
        return record.ToJsonString();
    }

    public int? LastStatusCode { get; private set; }
    public string? LastOutcome { get; private set; }
    public int LastBatchCount { get; private set; }

    public async Task<bool> FlushAsync(EventQueue queue, int maxCount, int maxBytes, CancellationToken token = default)
    {
        var batch = await queue.PeekAsync(maxCount, maxBytes, token);
        LastBatchCount = batch.Count;
        if (batch.Count == 0) return true;
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.Authorization = AuthenticationHeaderValue.Parse(_authorization);
        var ndjson = string.Join("", batch.Select(x => StampAtSend(x.Json, _utcNow().ToUnixTimeSeconds()) + "\n"));
        request.Content = Compress(ndjson);
        using var response = await _http.SendAsync(request, token);
        LastStatusCode = (int)response.StatusCode;
        if (response.StatusCode != System.Net.HttpStatusCode.OK)
        {
            LastOutcome = "http_error";
            return false;
        }
        // Lab policy: HTTP 200 alone acknowledges the entire batch. The response
        // body/count is not interpreted; upstream acceptance is not final routing.
        await queue.AcknowledgeAsync(batch.Select(x => x.Id), token);
        LastOutcome = "acknowledged";
        return true;
    }

    private static ByteArrayContent Compress(string ndjson)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest))
            gzip.Write(Encoding.UTF8.GetBytes(ndjson));
        var content = new ByteArrayContent(buffer.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/ndjson") { CharSet = "utf-8" };
        content.Headers.ContentEncoding.Add("gzip");
        return content;
    }
}
