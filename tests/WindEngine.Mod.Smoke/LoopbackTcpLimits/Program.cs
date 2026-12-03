using System.Net;
using System.Net.Sockets;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("loopback-limits.check", "System.Int32", ["System.Int32"])]

const string guestName = "LoopbackTcpLimitGuest.dll";
var package = new ModPackage(guestName, new Dictionary<string, byte[]>
{
    [guestName] = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, guestName))
});
var backend = new DotNetModBackend().WithLoopbackTcpListeners(new IPEndPoint(IPAddress.Loopback, 0));
using var session = new ModSession(typeof(Program).Assembly);
session.Reload(backend, package);

int port = Call(LoopbackLimitCommand.Open);
Require(port > 0, "Expected an OS-assigned port.");
Call(LoopbackLimitCommand.Fill);
RejectAtCapacity(LoopbackLimitCommand.ConstructListener);
RejectAtCapacity(LoopbackLimitCommand.BeginAccept);

using var first = new TcpClient();
first.Connect(IPAddress.Loopback, port);
Require(SpinWait.SpinUntil(() => Call(LoopbackLimitCommand.IsPending) == 1, TimeSpan.FromSeconds(1)),
    "The rejected accept removed the pending connection.");
Call(LoopbackLimitCommand.StopIdleListener);
Require(Call(LoopbackLimitCommand.AcceptOnStoppedListener) == 1, "Accept unexpectedly succeeded on a stopped listener.");
Call(LoopbackLimitCommand.BeginAccept);
Require(Call(LoopbackLimitCommand.FinishAccept) == 1, "Expected the freed slot to allow an accepted client.");
RejectAtCapacity(LoopbackLimitCommand.ConstructListener);
RejectAtCapacity(LoopbackLimitCommand.BeginAccept);

Call(LoopbackLimitCommand.CloseClient);
Call(LoopbackLimitCommand.BeginAccept);
RejectAtCapacity(LoopbackLimitCommand.ConstructListener);
using var second = new TcpClient();
second.Connect(IPAddress.Loopback, port);
Require(Call(LoopbackLimitCommand.FinishAccept) == 1, "Expected to accept again after closing the first client.");

session.Reload(backend, package);
second.ReceiveTimeout = 1000;
Require(second.GetStream().ReadByte() == -1, "Reload left the accepted connection open.");
Console.WriteLine("PASS loopback TCP quota and capacity recovery");

static int Call(LoopbackLimitCommand command)
{
    Require(ModDispatch.TryInvoke("LoopbackTcpLimits:loopback-limits.check", null, [(int)command], (_, _) => -1, out var result),
        "The loopback limits hook was not installed.");
    return (int)result!;
}

static void RejectAtCapacity(LoopbackLimitCommand command)
{
    try
    {
        Call(command);
    }
    catch (InvalidOperationException error) when (error.InnerException?.Message == "Too many open or pending mod TCP sockets.")
    {
        return;
    }
    throw new InvalidOperationException($"{command} bypassed the TCP socket limit.");
}

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
