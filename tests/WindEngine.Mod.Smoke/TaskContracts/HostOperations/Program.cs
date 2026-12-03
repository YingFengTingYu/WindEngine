using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("host-operations.start", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("host-operations.tail", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("host-operations.observe", "System.Int32", [])]
[assembly: ModHookExport("host-operations.release", "System.Int32", [])]
[assembly: ModHookExport("host-operations.finish", "System.Int32", ["System.Int32"])]

string path = typeof(HostOperationCases).Assembly.Location;
string entry = Path.GetFileName(path);
var package = new ModPackage(entry, new Dictionary<string, byte[]> { [entry] = File.ReadAllBytes(path) });
var backend = new ObservedBackend(new DotNetModBackend().WithLoopbackTcpListeners(new IPEndPoint(IPAddress.Loopback, 0)));
object receiver = new();
int borrowedCalls = 0;
int legitimateCalls = 0;
using var session = new ModSession(typeof(Program).Assembly)
{
    GameApi = (target, id, args) =>
    {
        Check(ReferenceEquals(target, receiver), "The active game API must receive the hook receiver.");
        switch (id)
        {
            case "connect": Connect((int)args[0]!); return null;
            case "value": return 100;
            default: borrowedCalls++; return null;
        }
    }
};

session.Reload(backend, package);
int port = Call("start", 1);
Connect(port);
Check(Call("observe") == 117, "The pre-entry pump must complete both continuations before the observing hook.");
Check(borrowedCalls == 0 && legitimateCalls == 1, "A pre-entry continuation borrowed the hook's game API or Proceed.");

session.Reload(backend, package);
port = Call("start", 0);
Check(Call("tail", port) == 0, "The tail hook unexpectedly ran the continuations during its body.");
Check(backend.PendingCount == 0, "The tail pump must settle the native accept before leaving the hook.");
Check(borrowedCalls == 0 && legitimateCalls == 1, "A tail continuation borrowed the hook's game API or Proceed.");
Check(Call("observe") == 117, "The tail pump must complete both continuations.");
Check(borrowedCalls == 0 && legitimateCalls == 2, "The next hook must retain its game API and Proceed.");
Check(Call("release") == 120, "Hook isolation must survive awaiting another task on the VM.");
Check(borrowedCalls == 0 && legitimateCalls == 3, "A later continuation borrowed the hook's game API or Proceed.");

session.Reload(backend, package);
Call("start", 1);
Check(Call("finish", 1) == 1, "A blocking guest await must observe cancellation with the original guest token.");

session.Reload(backend, package);
Call("start", 0);
Check(Call("finish", 0) == 1, "Stopping the listener must surface the pending accept's native error in the guest.");

session.Reload(backend, package);
port = Call("start", 1);
var completedAccept = (Task<TcpClient>)backend.PendingAccept();
Connect(port);
var acceptedSocket = completedAccept.Result.Client;
session.Reload(backend, package);
Check(acceptedSocket.SafeHandle.IsClosed, "Reload must close a peer accepted by the host and still unclaimed by the VM.");

session.Reload(backend, package);
Call("start", 0);
var pendingAccept = backend.PendingAccept();
session.Dispose();
try { pendingAccept.Wait(TimeSpan.FromSeconds(1)); }
catch (AggregateException) when (pendingAccept.IsCanceled) { }
Check(pendingAccept.IsCanceled, "Retiring the session must cancel pending native accepts.");

Console.WriteLine("Host completions ran on VM entry and exit, preserved hook isolation, surfaced native cancellation and faults, and cleaned up on reload.");

int Call(string name, params object?[] args)
{
    var key = $"HostOperations:host-operations.{name}";
    Check(ModDispatch.TryInvoke(key, receiver, args, Original, out var result), $"No active hook '{key}'.");
    return (int)result!;
}

object Original(object? target, object?[] args)
{
    Check(ReferenceEquals(target, receiver), "Proceed must use the active hook receiver.");
    legitimateCalls++;
    return 10;
}

void Connect(int localPort)
{
    // Inspect this native task only to force completion on the desired side of VM entry.
    var pending = backend.PendingAccept();
    Check(!pending.IsCompleted, "A listening socket must be pending before its peer connects.");
    using var peer = new TcpClient();
    peer.Connect(IPAddress.Loopback, localPort);
    Check(pending.Wait(TimeSpan.FromSeconds(1)), "The native accept did not finish in time.");
}

static void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

internal sealed class ObservedBackend(DotNetModBackend backend) : IModBackend
{
    private IDisposable runtime = null!;

    public IDisposable Load(ModContext context, ModPackage package) => runtime = backend.Load(context, package);

    private IList Pending => (IList)runtime.GetType().GetField("hostTasks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime)!;

    internal int PendingCount => Pending.Count;

    internal Task PendingAccept() => (Task)Pending[0]!.GetType().GetProperty("Pending")!.GetValue(Pending[0])!;
}
