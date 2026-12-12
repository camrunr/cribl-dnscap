using System.IO.Compression;
using System.Text;

namespace DnsCap.Tests;

/// <summary>Reads an HTTP request body, decompressing the sender's gzip Content-Encoding.</summary>
public static class RequestBody
{
    public static async Task<string> ReadAsync(HttpRequestMessage request, CancellationToken token = default)
    {
        var bytes = await request.Content!.ReadAsByteArrayAsync(token);
        if (!request.Content.Headers.ContentEncoding.Contains("gzip")) return Encoding.UTF8.GetString(bytes);
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        return await reader.ReadToEndAsync(token);
    }
}
