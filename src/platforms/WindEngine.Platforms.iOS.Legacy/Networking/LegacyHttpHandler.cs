using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal sealed class LegacyHttpHandler : HttpMessageHandler
    {
        private const int MaximumBytes = 16 * 1024 * 1024;
        private static int nextId;
        private static readonly ConcurrentDictionary<int, PendingRequest> requests = new ConcurrentDictionary<int, PendingRequest>();
        private readonly CancellationTokenSource disposeCancellation = new CancellationTokenSource();
        private int disposed;
        private readonly bool allowAutoRedirect;

        internal LegacyHttpHandler(bool allowAutoRedirect = true) { this.allowAutoRedirect = allowAutoRedirect; }

        private sealed class PendingRequest
        {
            internal readonly TaskCompletionSource<HttpResponseMessage> Completion = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal required HttpRequestMessage Request;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            LegacyHttpNative.InitializeTrust();
            Uri uri = request.RequestUri ?? throw new InvalidOperationException("The HTTP request has no URL.");
            if (!uri.IsAbsoluteUri || (uri.Scheme != "https" && uri.Scheme != "http"))
            {
                throw new NotSupportedException("Only HTTP and HTTPS are supported.");
            }
            using CancellationTokenSource lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, disposeCancellation.Token);
            CancellationToken token = lifetime.Token;
            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers) { headers[header.Key] = string.Join(", ", header.Value); }
            byte[] body = Array.Empty<byte>();
            if (request.Content != null)
            {
                foreach (KeyValuePair<string, IEnumerable<string>> header in request.Content.Headers) { headers[header.Key] = string.Join(", ", header.Value); }
                using Stream input = await request.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using MemoryStream data = new MemoryStream();
                byte[] buffer = new byte[65536];
                int read;
                while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
                {
                    if (data.Length + read > MaximumBytes) { throw new HttpRequestException("HTTP request exceeds the 16 MiB limit."); }
                    data.Write(buffer, 0, read);
                }
                body = data.ToArray();
            }
            headers.Remove("Content-Length");
            string headerJson = JsonSerializer.Serialize(headers, LegacyHttpJsonContext.Default.DictionaryStringString);
            PendingRequest pending = new PendingRequest { Request = request };
            int identifier = Interlocked.Increment(ref nextId);
            requests[identifier] = pending;
            try
            {
                token.ThrowIfCancellationRequested();
                Start(identifier, uri.AbsoluteUri, request.Method.Method, headerJson, body, allowAutoRedirect);
                using CancellationTokenRegistration registration = token.Register(() =>
                {
                    LegacyHttpNative.WindLegacyHttp_Cancel(identifier);
                    pending.Completion.TrySetCanceled(token);
                });
                return await pending.Completion.Task.ConfigureAwait(false);
            }
            finally
            {
                requests.TryRemove(identifier, out _);
            }
        }

        private static unsafe void Start(int identifier, string url, string method, string headers, byte[] body, bool allowAutoRedirect)
        {
            fixed (byte* pointer = body)
            {
                LegacyHttpNative.WindLegacyHttp_Start(identifier, url, method, headers, (nint)pointer, body.Length, allowAutoRedirect ? 1 : 0, &Completed);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Completed(int identifier, int status, nint bytes, int length, nint headers, nint error, int errorCode)
        {
            if (!requests.TryRemove(identifier, out PendingRequest? pending)) { return; }
            HttpResponseMessage? response = null;
            try
            {
                if (error != 0)
                {
                    throw new HttpRequestException(Marshal.PtrToStringUTF8(error) + " (code=" + errorCode + ")");
                }
                if (status < 100 || status > 599 || length < 0 || length > MaximumBytes) { throw new HttpRequestException("Invalid HTTP response."); }
                byte[] data = new byte[length];
                if (length != 0) { Marshal.Copy(bytes, data, 0, length); }
                response = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(data), RequestMessage = pending.Request };
                Dictionary<string, string>? values = JsonSerializer.Deserialize(Marshal.PtrToStringUTF8(headers) ?? "{}", LegacyHttpJsonContext.Default.DictionaryStringString);
                if (values != null)
                {
                    foreach (KeyValuePair<string, string> header in values)
                    {
                        if (!response.Headers.TryAddWithoutValidation(header.Key, header.Value)) { response.Content.Headers.TryAddWithoutValidation(header.Key, header.Value); }
                    }
                }
                response.Content.Headers.ContentLength = data.Length;
                if (!pending.Completion.TrySetResult(response)) { response.Dispose(); }
            }
            catch (Exception failure)
            {
                response?.Dispose();
                pending.Completion.TrySetException(failure);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref disposed, 1) == 0) { disposeCancellation.Cancel(); }
            base.Dispose(disposing);
        }
    }

    [System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, string>))]
    internal partial class LegacyHttpJsonContext : System.Text.Json.Serialization.JsonSerializerContext
    {
    }
}