namespace WindEngine.Platforms.iOS.Legacy;

public static class LegacyIOSHttp
{
    /// <summary>Creates an NSURLSession-backed HTTP client for the legacy iOS host. The caller owns the client.</summary>
    public static HttpClient CreateClient(bool allowAutoRedirect = true) =>
        new(new LegacyHttpHandler(allowAutoRedirect));
}
