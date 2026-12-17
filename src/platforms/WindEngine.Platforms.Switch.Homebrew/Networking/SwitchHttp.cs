namespace WindEngine.Platforms.Switch.Homebrew;

public static class SwitchHttp
{
    /// <summary>Creates an HTTP/1.1 client for use after the libnx host has started. The caller owns the client.</summary>
    public static HttpClient CreateClient(bool allowAutoRedirect = true) =>
        new(new SwitchHttpHandler(allowAutoRedirect: allowAutoRedirect));
}
