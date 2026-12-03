using System.Net;
using System.Net.Sockets;
using WindEngine.Mod;

public static class HostOperationCases
{
    private static TcpListener listener = null!;
    private static CancellationTokenSource cancellation = null!;
    private static TaskCompletionSource signal = null!;
    private static Task probe = null!;
    private static int state;

    [ModCallback("host-operations.start")]
    public static int Start(int useToken)
    {
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        cancellation = new CancellationTokenSource();
        signal = new TaskCompletionSource();
        probe = Probe(listener, useToken != 0, cancellation.Token);
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [ModCallback("host-operations.tail")]
    public static int Tail(int port)
    {
        ModApi.Call("connect", port);
        return state;
    }

    [ModCallback("host-operations.observe")]
    public static int Observe() => state + (int)ModApi.Call("value")! + (int)ModApi.Proceed()!;

    [ModCallback("host-operations.release")]
    public static int Release()
    {
        signal.SetResult();
        return Observe();
    }

    [ModCallback("host-operations.finish")]
    public static int Finish(int cancel)
    {
        if (cancel != 0)
        {
            cancellation.Cancel();
        }
        else
        {
            listener.Stop();
        }

        try
        {
            probe.GetAwaiter().GetResult();
            return 0;
        }
        catch (OperationCanceledException error)
        {
            return cancel != 0 && error.CancellationToken == cancellation.Token ? 1 : 0;
        }
        catch (SocketException)
        {
            return cancel == 0 ? 1 : 0;
        }
        catch (ObjectDisposedException)
        {
            return cancel == 0 ? 1 : 0;
        }
    }

    private static async Task Probe(TcpListener accepting, bool useToken, CancellationToken token)
    {
        using var connection = useToken ? await accepting.AcceptTcpClientAsync(token).ConfigureAwait(false) :
            await accepting.AcceptTcpClientAsync().ConfigureAwait(false);
        state = 1;
        CheckScope();
        await Task.Yield();
        CheckScope();
        await signal.Task;
        CheckScope();
    }

    private static void CheckScope()
    {
        try { ModApi.Call("forbidden"); }
        catch (InvalidOperationException) { state += 1; }

        try { ModApi.Proceed(); }
        catch (InvalidOperationException) { state += 2; }
    }
}
