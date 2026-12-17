using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace WindEngine.Platforms.Switch.Homebrew
{
    // Keep .NET's HTTP framing, pooling and streaming.
    // Only the secure connection stream comes from public libnx SSL instead of OpenSSL PAL.
    internal sealed class SwitchHttpHandler : HttpMessageHandler
    {
        private readonly HttpMessageInvoker plain;
        private readonly HttpMessageInvoker secure;
        private readonly CookieContainer cookies = new();
        private readonly Func<DnsEndPoint, bool, CancellationToken, ValueTask<Stream>> connect;
        private volatile bool disposed;
        private readonly bool allowAutoRedirect;

        internal SwitchHttpHandler(Func<DnsEndPoint, bool, CancellationToken, ValueTask<Stream>> connect = null, bool allowAutoRedirect = true)
        {
            this.allowAutoRedirect = allowAutoRedirect;
            this.connect = connect ?? ConnectAsync;
            plain = CreateInvoker(false);
            secure = CreateInvoker(true);
        }

        private HttpMessageInvoker CreateInvoker(bool encrypted)
        {
            SocketsHttpHandler handler = new()
            {
                UseProxy = false,
                UseCookies = false,
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.None,
                ConnectTimeout = TimeSpan.FromSeconds(20),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectCallback = (context, token) => connect(context.DnsEndPoint, encrypted, token)
            };
            return new HttpMessageInvoker(handler);
        }

        private static async ValueTask<Stream> ConnectAsync(DnsEndPoint endpoint, bool encrypted, CancellationToken token)
        {
            Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(endpoint, token).ConfigureAwait(false);
                return encrypted
                    ? await SwitchTlsStream.ConnectAsync(socket, endpoint.Host, token).ConfigureAwait(false)
                    : new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Uri uri = request.RequestUri ?? throw new ArgumentException("A request URI is required.");
            if (request.Version.Major > 1 && request.VersionPolicy != HttpVersionPolicy.RequestVersionOrLower)
            {
                throw new PlatformNotSupportedException("The libnx HTTP transport currently supports HTTP/1.1.");
            }
            HttpMethod method = request.Method;
            byte[] body = request.Content == null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            for (int redirects = 0; ; redirects++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool encrypted = IsSecure(uri);
                using HttpRequestMessage outbound = Clone(request, method, uri, body, redirects > 0);
                HttpResponseMessage response = await (encrypted ? secure : plain)
                    .SendAsync(outbound, cancellationToken).ConfigureAwait(false);
                // Expose the real destination, not the internal cleartext HTTP framing URI.
                outbound.RequestUri = uri;
                response.RequestMessage = outbound;
                if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string> setCookies))
                {
                    foreach (string value in setCookies)
                    {
                        try { cookies.SetCookies(uri, value); }
                        catch (CookieException) { }
                    }
                }
                int status = (int)response.StatusCode;
                if (!allowAutoRedirect || status is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location == null)
                {
                    return response;
                }
                Uri next;
                try { next = new Uri(uri, response.Headers.Location); }
                catch { response.Dispose(); throw; }
                // A redirect cannot bypass the adapter's scheme policy or turn TLS into cleartext.
                if (!IsSupported(next) || (encrypted && !IsSecure(next))) { return response; }
                if (next.Fragment.Length == 0 && uri.Fragment.Length != 0)
                {
                    next = new UriBuilder(next) { Fragment = uri.Fragment }.Uri;
                }
                if (redirects >= 10)
                {
                    response.Dispose();
                    throw new HttpRequestException("Too many HTTP redirects.");
                }
                response.Dispose();
                if ((status == 303 && method != HttpMethod.Head) || (status is 301 or 302 && method == HttpMethod.Post))
                {
                    method = HttpMethod.Get;
                    body = null;
                }
                uri = next;
            }
        }

        private HttpRequestMessage Clone(HttpRequestMessage source, HttpMethod method, Uri uri, byte[] body, bool redirected)
        {
            _ = IsSecure(uri); // Validate every initial and redirected scheme.
            Uri transportUri = new UriBuilder(uri) { Scheme = "http", Port = uri.Port }.Uri;
            HttpRequestMessage result = new(method, transportUri)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            };
            foreach (KeyValuePair<string, IEnumerable<string>> header in source.Headers)
            {
                if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                    (redirected && body == null && source.Content != null &&
                        (header.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
                         header.Key.Equals("Expect", StringComparison.OrdinalIgnoreCase) ||
                         header.Key.Equals("Trailer", StringComparison.OrdinalIgnoreCase))) ||
                    (redirected && (header.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
                                    header.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)))) { continue; }
                result.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            result.Headers.Host = !redirected && source.Headers.Host != null ? source.Headers.Host : uri.Authority;
            foreach (KeyValuePair<string, object> option in source.Options)
            {
                result.Options.Set(new HttpRequestOptionsKey<object>(option.Key), option.Value);
            }
            if (!result.Headers.Contains("Cookie"))
            {
                string value = cookies.GetCookieHeader(uri);
                if (value.Length != 0) { result.Headers.TryAddWithoutValidation("Cookie", value); }
            }
            if (body != null)
            {
                result.Content = new ByteArrayContent(body);
                foreach (KeyValuePair<string, IEnumerable<string>> header in source.Content.Headers)
                {
                    result.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }
            return result;
        }

        private static bool IsSecure(Uri uri) => uri.Scheme switch
        {
            "https" => true,
            "http" => false,
            _ => throw new NotSupportedException("Only HTTP(S) URLs are supported.")
        };

        private static bool IsSupported(Uri uri) => uri.Scheme is "https" or "http";

        protected override void Dispose(bool disposing)
        {
            if (disposing) { disposed = true; secure.Dispose(); plain.Dispose(); }
            base.Dispose(disposing);
        }
    }
}