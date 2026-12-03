using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal sealed class LoopbackScenario(LoopbackHookHost host, ModPackage package, ModPackage failedEntry)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private SocketErrorDetails? socketError;

    internal void Run()
    {
        var defaults = new DotNetModBackend(new DotNetModLimits(1_000_000, Timeout));
        using var occupied = Bind(0);
        int occupiedPort = PortOf(occupied);
        int reloadPort = ReservePort();
        IPEndPoint[] grant = [Endpoint(0), Endpoint(reloadPort)];
        var backend = defaults.WithLoopbackTcpListeners(grant);
        grant[0].Address = IPAddress.Any;
        grant[1].Port = occupiedPort;

        CheckDisabled(defaults);
        using var first = Session(1);
        first.Reload(backend, package);
        Expect(1, LoopbackCommand.Start, LoopbackStage.Denied, occupiedPort);
        Expect(1, LoopbackCommand.StartWildcard, LoopbackStage.Denied);
        CheckSocketErrors(defaults.WithLoopbackTcpListeners(Endpoint(occupiedPort)), occupiedPort);

        int firstPort = Start(1);
        using var second = Session(2);
        second.Reload(backend, package);
        int secondPort = Start(2);
        Require(firstPort != secondPort, "Two active sessions returned the same local endpoint.");
        Expect(2, LoopbackCommand.Exchange, LoopbackStage.Accepting);

        RoundTrip(1, firstPort);
        Expect(1, LoopbackCommand.CancelAccept, LoopbackStage.Accepting);
        _ = Call(1, LoopbackCommand.Cancel);
        WaitFor(1, LoopbackStage.AcceptCanceled);

        Expect(1, LoopbackCommand.CancelRead, LoopbackStage.Accepting);
        using (TcpClient client = Connect(firstPort))
        {
            WaitFor(1, LoopbackStage.Accepted);
            _ = Call(1, LoopbackCommand.Cancel);
            WaitFor(1, LoopbackStage.ReadCanceled);
            CheckEof(client);
        }

        Expect(1, LoopbackCommand.StopAccept, LoopbackStage.Accepting);
        _ = Call(1, LoopbackCommand.Stop);
        WaitFor(1, LoopbackStage.Stopped);
        Expect(2, LoopbackCommand.Observe, LoopbackStage.Accepting);

        Require(Start(1, reloadPort) == reloadPort, "The listener did not bind its granted fixed port.");
        Expect(1, LoopbackCommand.CancelAccept, LoopbackStage.Accepting);
        try
        {
            first.Reload(backend, failedEntry);
            throw new InvalidOperationException("The failing mod entry loaded successfully.");
        }
        catch (Exception error) when (error.GetBaseException().Message == "Loopback replacement failed in ModEntry.")
        {
            Expect(1, LoopbackCommand.Observe, LoopbackStage.Accepting);
            _ = ReadCollision(reloadPort);
        }
        first.Reload(backend, package);
        VerifyPortAvailable(reloadPort);
        Expect(1, LoopbackCommand.Observe, LoopbackStage.Idle);
        Require(Start(1, reloadPort) == reloadPort, "The replacement mod failed to bind the retired listener's port.");
        Expect(1, LoopbackCommand.CancelAccept, LoopbackStage.Accepting);
        first.Dispose();
        VerifyPortAvailable(reloadPort);

        // The other session was already awaiting this exchange while the first session was canceled, stopped, and replaced.
        RoundTrip(2, secondPort, alreadyAccepting: true);
        Expect(2, LoopbackCommand.CancelRead, LoopbackStage.Accepting);
        using (TcpClient client = Connect(secondPort))
        {
            WaitFor(2, LoopbackStage.Accepted);
            second.Dispose();
            CheckEof(client, allowReset: true);
        }
    }

    private void CheckDisabled(DotNetModBackend backend)
    {
        using var session = Session(1);
        try
        {
            session.Reload(backend, package);
        }
        catch (Exception error) when (error.ToString().Contains("unavailable framework call", StringComparison.Ordinal) &&
                                      error.ToString().Contains("System.Net.Sockets.TcpListener", StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException("The default backend accepted a mod with a reachable TCP listener.");
    }

    private void CheckSocketErrors(DotNetModBackend backend, int occupiedPort)
    {
        using var session = Session(3);
        session.Reload(backend, package);
        Expect(3, LoopbackCommand.Collision, LoopbackStage.AddressOccupied, occupiedPort);
        Require(socketError == ReadCollision(occupiedPort), "A guest socket bind error differed from the CLR socket error.");

        socketError = null;
        Expect(3, LoopbackCommand.ConstructSocketError, LoopbackStage.Idle);
        Require(socketError == SocketErrorDetails.From(new SocketException((int)SocketError.AddressAlreadyInUse)),
            "A guest SocketException constructed from a SocketError differed from the CLR exception.");
    }

    private ModSession Session(int slot) => host.CreateSession((receiver, name, args) =>
    {
        host.VerifyCallbackContext(receiver);
        switch (name, args)
        {
            case ("slot", []):
                return slot;
            case ("socket-continuation", []):
                return null;
            case ("socket-error", [string type, string nameOfCode, int socket, int code, int native, int external]):
                socketError = new SocketErrorDetails(type, nameOfCode, socket, code, native, external);
                return null;
            default:
                throw new InvalidOperationException($"Unexpected guest game API call {name}.");
        }
    });

    private void RoundTrip(int slot, int port, bool alreadyAccepting = false)
    {
        if (!alreadyAccepting)
        {
            Expect(slot, LoopbackCommand.Exchange, LoopbackStage.Accepting);
        }
        using TcpClient client = Connect(port);
        NetworkStream stream = client.GetStream();
        using var timeout = new CancellationTokenSource(Timeout);
        WaitFor(slot, LoopbackStage.Accepted);
        stream.WriteAsync(new byte[] { 0x12 }, timeout.Token).AsTask().GetAwaiter().GetResult();
        WaitFor(slot, LoopbackStage.FirstByte);
        stream.WriteAsync(new byte[] { 0x34 }, timeout.Token).AsTask().GetAwaiter().GetResult();
        WaitFor(slot, LoopbackStage.Exchanged);
        byte[] response = new byte[4];
        stream.ReadExactlyAsync(response, timeout.Token).AsTask().GetAwaiter().GetResult();
        Require(response.AsSpan().SequenceEqual(new byte[] { 0xB1, 0x12, 0x34, 0xB4 }),
            $"Unexpected reply bytes {Convert.ToHexString(response)}.");
        CheckEof(client);
    }

    private void WaitFor(int slot, LoopbackStage expected)
    {
        var elapsed = Stopwatch.StartNew();
        LoopbackStage actual;
        do
        {
            actual = (LoopbackStage)Call(slot, LoopbackCommand.Observe);
            if (actual == expected) return;
            Thread.Sleep(1);
        }
        while (elapsed.Elapsed < Timeout);
        throw new TimeoutException($"Session {slot} waited for {expected}, last stage {actual}.");
    }

    private int Start(int slot, int port = 0)
    {
        int actual = Call(slot, LoopbackCommand.Start, port);
        Require(actual is > 1024 and <= 65535, $"Session {slot} returned invalid local port {actual}.");
        return actual;
    }

    private void Expect(int slot, LoopbackCommand command, LoopbackStage expected, int port = 0)
    {
        var actual = (LoopbackStage)Call(slot, command, port);
        Require(actual == expected, $"Session {slot} {command} returned {actual}, expected {expected}.");
    }

    private int Call(int slot, LoopbackCommand command, int port = 0) =>
        (int)host.Invoke("loopback.tick", [slot, (int)command, port])!;

    private static TcpClient Connect(int port)
    {
        var client = new TcpClient(AddressFamily.InterNetwork);
        using var timeout = new CancellationTokenSource(Timeout);
        try
        {
            client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).AsTask().GetAwaiter().GetResult();
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static void CheckEof(TcpClient client, bool allowReset = false)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        try
        {
            int read = client.GetStream().ReadAsync(new byte[1], timeout.Token).AsTask().GetAwaiter().GetResult();
            Require(read == 0, "The peer sent extra bytes when closing the connection.");
        }
        catch (IOException error) when (allowReset && error.InnerException is SocketException
            { SocketErrorCode: SocketError.ConnectionAborted or SocketError.ConnectionReset })
        {
        }
    }

    internal static void VerifyPortAvailable(int port)
    {
        using var listener = Bind(port);
    }

    private static int ReservePort()
    {
        using var listener = Bind(0);
        return PortOf(listener);
    }

    private static TcpListener Bind(int port)
    {
        var listener = new TcpListener(Endpoint(port)) { ExclusiveAddressUse = true };
        try
        {
            listener.Start();
            return listener;
        }
        catch
        {
            listener.Dispose();
            throw;
        }
    }

    private static SocketErrorDetails ReadCollision(int port)
    {
        try { using var listener = Bind(port); }
        catch (SocketException error) { return SocketErrorDetails.From(error); }
        throw new InvalidOperationException($"Expected loopback port {port} to be occupied.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static int PortOf(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private static IPEndPoint Endpoint(int port) => new(IPAddress.Loopback, port);

    private readonly record struct SocketErrorDetails(string Type, string Name, int Socket, int Code, int Native, int External)
    {
        internal static SocketErrorDetails From(SocketException error) =>
            new(error.GetType().FullName!, error.SocketErrorCode.ToString(), (int)error.SocketErrorCode,
                error.ErrorCode, error.NativeErrorCode, ((ExternalException)error).ErrorCode);
    }
}
