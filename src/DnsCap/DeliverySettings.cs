namespace DnsCap;

public sealed record DeliverySettings(Uri Endpoint, string Authorization)
{
    public static DeliverySettings FromValues(string endpoint, string token)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new ArgumentException("An HTTPS ingestion endpoint is required", nameof(endpoint));
        if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("A token is required", nameof(token));
        var bulkUri = uri.AbsolutePath.TrimEnd('/') is "" or "/"
            ? new Uri(uri, "/cribl/_bulk")
            : uri;
        return new DeliverySettings(bulkUri, "Bearer " + token.Trim());
    }

    public static DeliverySettings FromEnvironment() => FromValues(
        Environment.GetEnvironmentVariable("DNSCAP_CRIBL_URL") ?? "",
        Environment.GetEnvironmentVariable("DNSCAP_CRIBL_TOKEN") ?? "");
}
