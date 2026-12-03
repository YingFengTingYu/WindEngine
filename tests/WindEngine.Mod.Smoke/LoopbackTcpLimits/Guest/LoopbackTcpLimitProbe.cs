using System.Net;
using System.Net.Sockets;
using WindEngine.Mod;

public static class LoopbackTcpLimitProbe
{
    private static TcpListener? listener;
    private static TcpListener[]? idleListeners;
    private static Task<TcpClient>? accept;
    private static TcpClient? client;

    [ModCallback("loopback-limits.check")]
    public static int Check(int command)
    {
        switch ((LoopbackLimitCommand)command)
        {
            case LoopbackLimitCommand.Open:
                listener = new TcpListener(new IPEndPoint(IPAddress.Loopback, 0));
                listener.Start(4);
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            case LoopbackLimitCommand.Fill:
                idleListeners = new TcpListener[255];
                for (int i = 0; i < idleListeners.Length; i++)
                {
                    idleListeners[i] = new TcpListener(IPAddress.Loopback, 0);
                }
                break;
            case LoopbackLimitCommand.ConstructListener:
                _ = new TcpListener(IPAddress.Loopback, 0);
                break;
            case LoopbackLimitCommand.BeginAccept:
                accept = listener!.AcceptTcpClientAsync();
                break;
            case LoopbackLimitCommand.IsPending:
                return listener!.Pending() ? 1 : 0;
            case LoopbackLimitCommand.StopIdleListener:
                idleListeners![0].Stop();
                break;
            case LoopbackLimitCommand.AcceptOnStoppedListener:
                try
                {
                    _ = idleListeners![0].AcceptTcpClientAsync();
                }
                catch (InvalidOperationException)
                {
                    return 1;
                }
                throw new InvalidOperationException("The stopped listener accepted a connection.");
            case LoopbackLimitCommand.FinishAccept:
                client = accept!.GetAwaiter().GetResult();
                return client.Connected ? 1 : 0;
            case LoopbackLimitCommand.CloseClient:
                client!.Close();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(command));
        }
        return 0;
    }
}
