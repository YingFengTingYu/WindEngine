using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using WindEngine.Mod;

public static class LoopbackGuest
{
    private const byte Sentinel = 0xAA;
    private static TcpListener? listener;
    private static Task? pending;
    private static CancellationTokenSource? lifetime;
    private static LoopbackStage stage;

    [ModCallback("loopback.tick")]
    public static int Tick(int slot, int operation, int port)
    {
        if (slot != (int)ModApi.Call("slot")!)
        {
            return (int)ModApi.Proceed()!;
        }

        var command = (LoopbackCommand)operation;
        switch (command)
        {
            case LoopbackCommand.Start:
            case LoopbackCommand.StartWildcard:
            case LoopbackCommand.Collision:
                try
                {
                    var address = command == LoopbackCommand.StartWildcard ? IPAddress.Any : IPAddress.Loopback;
                    var next = command == LoopbackCommand.Collision
                        ? new TcpListener(new IPEndPoint(address, port))
                        : new TcpListener(address, port);
                    next.Start();
                    listener = next;
                    var bound = (IPEndPoint)next.LocalEndpoint;
                    if (bound.AddressFamily != address.AddressFamily || bound.AddressFamily.ToString() != "InterNetwork")
                        throw new InvalidOperationException("Unexpected IPv4 address family.");
                    return bound.Port;
                }
                catch (UnauthorizedAccessException)
                {
                    return (int)LoopbackStage.Denied;
                }
                catch (SocketException error) when (command == LoopbackCommand.Collision)
                {
                    ReportSocketError(error);
                    return (int)LoopbackStage.AddressOccupied;
                }
            case LoopbackCommand.ConstructSocketError:
                ReportSocketError(new SocketException((int)SocketError.AddressAlreadyInUse));
                break;
            case LoopbackCommand.Exchange:
            case LoopbackCommand.CancelAccept:
            case LoopbackCommand.CancelRead:
            case LoopbackCommand.StopAccept:
                if (pending != null)
                {
                    pending.GetAwaiter().GetResult();
                    lifetime!.Dispose();
                }
                lifetime = new CancellationTokenSource();
                stage = LoopbackStage.Accepting;
                pending = command switch
                {
                    LoopbackCommand.Exchange => Exchange(lifetime.Token),
                    LoopbackCommand.StopAccept => AwaitStop(),
                    _ => AwaitCancellation(command, lifetime.Token)
                };
                break;
            case LoopbackCommand.Cancel:
                lifetime!.Cancel();
                break;
            case LoopbackCommand.Stop:
                listener!.Stop();
                listener = null;
                break;
            case LoopbackCommand.Observe:
                if (pending?.IsCompleted == true)
                {
                    pending.GetAwaiter().GetResult();
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
        return (int)stage;
    }

    private static async Task Exchange(CancellationToken token)
    {
        using TcpClient client = await listener!.AcceptTcpClientAsync(token).ConfigureAwait(false);
        using NetworkStream stream = client.GetStream();
        VerifyNoGameAccess();
        stage = LoopbackStage.Accepted;

        byte[] request = [Sentinel, Sentinel, Sentinel, Sentinel, Sentinel, Sentinel, Sentinel];
        int received = await stream.ReadAsync(request.AsMemory(1, 3), token).ConfigureAwait(false);
        if (received != 1 || request[0] != Sentinel || request[2] != Sentinel || request[3] != Sentinel || request[4] != Sentinel)
        {
            throw new InvalidOperationException("The memory read changed bytes outside the received portion of its slice.");
        }
        stage = LoopbackStage.FirstByte;
        received = await stream.ReadAsync(request, 4, 2, token).ConfigureAwait(false);
        if (received != 1 || request[3] != Sentinel || request[5] != Sentinel || request[6] != Sentinel)
        {
            throw new InvalidOperationException("The array read changed bytes outside the received portion of its slice.");
        }

        byte[] response = [Sentinel, 0xB1, request[1], request[4], 0xB4, Sentinel];
        await stream.WriteAsync(response, 1, 2, token).ConfigureAwait(false);
        ReadOnlyMemory<byte> memory = response;
        await stream.WriteAsync(memory.Slice(3, 2), token).ConfigureAwait(false);
        client.Client.Shutdown(SocketShutdown.Send);
        stage = LoopbackStage.Exchanged;
    }

    private static async Task AwaitCancellation(LoopbackCommand command, CancellationToken token)
    {
        try
        {
            using TcpClient client = await listener!.AcceptTcpClientAsync(token).ConfigureAwait(false);
            if (command == LoopbackCommand.CancelRead)
            {
                using NetworkStream stream = client.GetStream();
                stage = LoopbackStage.Accepted;
                await stream.ReadAsync(new byte[1].AsMemory(), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException error) when (error.CancellationToken == token && token.IsCancellationRequested)
        {
            stage = command == LoopbackCommand.CancelRead ? LoopbackStage.ReadCanceled : LoopbackStage.AcceptCanceled;
            return;
        }
        throw new InvalidOperationException("A pending socket operation returned without its cancellation token.");
    }

    private static async Task AwaitStop()
    {
        try
        {
            using TcpClient client = await listener!.AcceptTcpClientAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException or InvalidOperationException)
        {
            stage = LoopbackStage.Stopped;
            return;
        }
        throw new InvalidOperationException("A stopped listener accepted a connection.");
    }

    private static void VerifyNoGameAccess()
    {
        try { ModApi.Call("socket-continuation"); }
        catch (InvalidOperationException error) when (error.Message == "Game calls are available inside gameplay hooks.")
        {
            return;
        }
        throw new InvalidOperationException("A socket continuation obtained a later callback's game API.");
    }

    private static void ReportSocketError(SocketException error) =>
        ModApi.Call("socket-error", error.GetType().FullName, error.SocketErrorCode.ToString(), (int)error.SocketErrorCode, error.ErrorCode,
            ((Win32Exception)error).NativeErrorCode, ((ExternalException)error).ErrorCode);
}
