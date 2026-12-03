using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("nkg.health.start", "System.Int32", [])]
[assembly: ModHookExport("nkg.health.pump", "System.Void", [])]
[assembly: ModHookExport("nkg.health.stop", "System.Void", [])]
[assembly: ModHookExport("nkg.stream.frame", "System.Int32", [])]
[assembly: ModHookExport("nkg.stream.release", "System.Void", [])]

internal static class NkgLoopbackScenario
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    internal static void Run(LoopbackHookHost host, string mode, string directory)
    {
        var pinned = ReadPinnedPackage(directory);
        var backend = new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(15)))
            .WithExplicitGarbageCollection().WithPackageFileSystem();
        using var session = host.CreateSession();
        const int fixedPort = 5067;
        LoopbackScenario.VerifyPortAvailable(fixedPort);
        session.Reload(backend.WithLoopbackTcpListeners(new IPEndPoint(IPAddress.Loopback, fixedPort)), Package("Adapter.dll"));
        host.Invoke("leanclr.case", []);
        LoopbackScenario.VerifyPortAvailable(fixedPort);
        Console.WriteLine($"PASS {mode} ManagedNet10.NkgSmoke.Program.RunHostingWebDebugStartSmoke and fixed port release");

        session.Reload(backend.WithLoopbackTcpListeners(new IPEndPoint(IPAddress.Loopback, 0)), Package("NkgHealthGuest.dll"));
        if (host.Invoke("nkg.health.start", []) is not int port || port is <= 0 or > 65535)
        {
            throw new InvalidOperationException("NKG did not report a valid ephemeral port.");
        }
        DateTimeOffset capturedAt = RequestHealth(host, port);
        host.Invoke("nkg.health.stop", []);
        NkgStreamClient.VerifyConnectionRefused(port);
        Console.WriteLine($"PASS {mode} NKG GET /_nkg/debug/health returned 200 and status ok at {capturedAt:O}, then closed the listener");

        ModPackage Package(string entry) => new(entry, new Dictionary<string, byte[]>(pinned)
        {
            [entry] = File.ReadAllBytes(Path.Combine(directory, entry))
        });
    }

    internal static void RunStream(LoopbackHookHost host, string mode, string directory)
    {
        const string entry = "NkgStreamGuest.dll";
        var files = ReadPinnedPackage(directory);
        files[entry] = File.ReadAllBytes(Path.Combine(directory, entry));
        var backend = new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(15)))
            .WithExplicitGarbageCollection().WithPackageFileSystem()
            .WithLoopbackTcpListeners(new IPEndPoint(IPAddress.Loopback, 0));
        int? port = null;
        try
        {
            using var session = host.CreateSession();
            session.Reload(backend, new ModPackage(entry, files));
            if (host.Invoke("nkg.health.start", []) is not int openedPort || openedPort is <= 0 or > 65535)
            {
                throw new InvalidOperationException("NKG did not report a valid ephemeral port.");
            }
            port = openedPort;
            Exception? streamError = null;
            try
            {
                RequestHealth(host, openedPort);
                Console.WriteLine($"PASS {mode} GET /_nkg/debug/health returned HTTP 200 and status ok.");
                NkgStreamClient.Verify(openedPort, () => host.Invoke("nkg.health.pump", []),
                    () => (int)host.Invoke("nkg.stream.frame", [])!);
            }
            catch (Exception error)
            {
                streamError = error;
                throw;
            }
            finally
            {
                try
                {
                    try
                    {
                        host.Invoke("nkg.stream.release", []);
                    }
                    finally
                    {
                        host.Invoke("nkg.health.stop", []);
                    }
                }
                catch (Exception stopError) when (streamError != null)
                {
                    throw new AggregateException("NKG streaming and guest teardown failed.", streamError, stopError);
                }
            }
        }
        finally
        {
            if (port is { } finishedPort)
            {
                NkgStreamClient.VerifyConnectionRefused(finishedPort);
                Console.WriteLine($"PASS {mode} listener refused connections after unload.");
            }
        }
        Console.WriteLine($"PASS {mode} NKG snapshot stream.");
    }

    private static Dictionary<string, byte[]> ReadPinnedPackage(string directory)
    {
        const string guest = "ManagedNet10.NkgSmoke";
        using var stream = typeof(NkgLoopbackScenario).Assembly.GetManifestResourceStream("NkgBaseline.json");
        using var manifest = JsonDocument.Parse(stream!);
        var files = new Dictionary<string, byte[]>
        {
            [guest + ".dll"] = ReadPinned(guest + ".dll", manifest.RootElement.GetProperty("fixtureDlls").GetProperty(guest).GetString()!)
        };
        foreach (var dependency in manifest.RootElement.GetProperty("nkgDlls").EnumerateObject())
        {
            files.Add(dependency.Name, ReadPinned(dependency.Name, dependency.Value.GetString()!));
        }
        if (files.Count != 9)
        {
            throw new InvalidDataException("Expected the pinned guest and eight dependency DLLs.");
        }
        return files;

        byte[] ReadPinned(string file, string hash)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(directory, file));
            if (Convert.ToHexString(SHA256.HashData(bytes)) != hash)
            {
                throw new InvalidDataException($"Pinned NKG hash mismatch for {file}.");
            }
            return bytes;
        }
    }

    private static DateTimeOffset RequestHealth(LoopbackHookHost host, int port)
    {
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            MaxResponseContentBufferSize = 16 * 1024
        };
        using var timeout = new CancellationTokenSource(Timeout);
        var request = http.GetAsync($"http://127.0.0.1:{port}/_nkg/debug/health", timeout.Token);
        while (!request.IsCompleted)
        {
            timeout.Token.ThrowIfCancellationRequested();
            host.Invoke("nkg.health.pump", []);
            Thread.Sleep(1);
        }

        using var response = request.GetAwaiter().GetResult();
        string body = response.Content.ReadAsStringAsync(timeout.Token).GetAwaiter().GetResult();
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"NKG health returned HTTP {(int)response.StatusCode}. {body}");
        }
        using var json = JsonDocument.Parse(body);
        if (json.RootElement.GetProperty("status").GetString() != "ok" ||
            !json.RootElement.GetProperty("capturedAt").TryGetDateTimeOffset(out var capturedAt))
        {
            throw new InvalidDataException($"Unexpected NKG health response. {body}");
        }
        return capturedAt;
    }
}
