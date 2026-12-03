using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;

internal static class NkgStreamClient
{
    internal static void Verify(int port, Action pump, Func<int> publish)
    {
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/_nkg/debug/stream")
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        Console.WriteLine("GET /_nkg/debug/stream HTTP/1.1 (Accept: text/event-stream)");
        using var response = Await(http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token));
        Console.WriteLine($"HTTP/{response.Version} {(int)response.StatusCode} {response.Content.Headers.ContentType}");
        if (response.StatusCode != HttpStatusCode.OK)
        {
            string body = Await(response.Content.ReadAsStringAsync(timeout.Token));
            throw new InvalidOperationException($"Expected HTTP 200 for SSE. Response body: {body}");
        }
        if (response.Version != HttpVersion.Version11 ||
            response.Content.Headers.ContentType?.MediaType != "text/event-stream" ||
            response.Headers.CacheControl?.NoCache != true ||
            !response.Headers.Connection.Contains("keep-alive"))
        {
            throw new InvalidOperationException($"Expected HTTP/1.1 SSE headers. {response.Headers}");
        }
        Console.WriteLine("Response headers include Cache-Control: no-cache and Connection: keep-alive.");

        using var reader = new StreamReader(Await(response.Content.ReadAsStreamAsync(timeout.Token)));
        for (int frame = 1; frame <= 3; frame++)
        {
            if (publish() != frame)
            {
                throw new InvalidOperationException($"NKG did not advance to runtime frame {frame}.");
            }
            string? name = ReadLine();
            string? data = ReadLine();
            if (name != "event: snapshot" || data == null || !data.StartsWith("data: ", StringComparison.Ordinal) ||
                ReadLine() != string.Empty)
            {
                throw new InvalidDataException($"Incomplete SSE snapshot for frame {frame}. Event line: {name}");
            }

            using var json = JsonDocument.Parse(data[6..]);
            var item = json.RootElement.GetProperty("frame");
            if (item.GetProperty("sequence").GetInt64() != frame || item.GetProperty("frame").GetInt64() != frame ||
                item.GetProperty("source").GetString() != "RuntimeContext" ||
                !item.GetProperty("capturedAt").TryGetDateTimeOffset(out _) ||
                item.GetProperty("metrics").GetProperty("deltaSeconds").GetDouble() != 0.25 ||
                json.RootElement.GetProperty("snapshot").GetProperty("runtimes").GetArrayLength() != 1)
            {
                throw new InvalidDataException($"Unexpected SSE snapshot for frame {frame}. {data}");
            }
            Console.WriteLine($"event: snapshot, sequence={frame}, frame={frame}, source=RuntimeContext, deltaSeconds=0.25");
            Console.WriteLine(data);
        }

        string? ReadLine() => Await(reader.ReadLineAsync(timeout.Token).AsTask());

        T Await<T>(Task<T> task)
        {
            while (!task.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                pump();
                Thread.Sleep(1);
            }
            return task.GetAwaiter().GetResult();
        }
    }

    internal static void VerifyConnectionRefused(int port)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (SocketException error) when (error.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return;
        }
        throw new InvalidOperationException($"NKG still accepted connections on port {port} after disposal.");
    }
}
