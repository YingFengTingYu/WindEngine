using System.Runtime.InteropServices;
using System.Runtime.Loader;
using static RewardAction;

if (args is not [var phase, var mods])
{
    throw new ArgumentException("Usage: TupleRewardOracle <first|replacement|reinstalled> <framework directory>");
}

const int shrine = 0x0271;
const int caravan = 0x039A;
(int Start, (RewardAction Action, int Value)[] Actions) replay = phase switch
{
    "first" => (1, [(Queue, shrine), (Boost, 3), (Collect, 0), (Queue, caravan), (Boost, 1), (Collect, 0), (Queue, caravan)]),
    "replacement" => (8, [(Collect, 0), (Queue, caravan), (Boost, 4), (Collect, 0), (Queue, shrine)]),
    "reinstalled" => (13, [(Collect, 0), (Queue, caravan), (Boost, 2), (Collect, 0), (Queue, shrine), (Collect, 0), (Queue, caravan)]),
    _ => throw new ArgumentException($"Unknown replay phase '{phase}'.")
};

Directory.SetCurrentDirectory(Path.GetFullPath(mods));
var context = new AssemblyLoadContext("tuple reward oracle", isCollectible: true);
var guest = context.LoadFromAssemblyPath(Path.GetFullPath("cast/RewardGuest.dll"));
Func<int, int, int>? callback = guest.GetType("TupleRewards", throwOnError: true)!
    .GetMethod("OnReward")!.CreateDelegate<Func<int, int, int>>();

Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} {RuntimeInformation.FrameworkDescription}");
for (int index = 0; index < replay.Actions.Length; index++)
{
    int frame = replay.Start + index;
    if (frame == 5)
    {
        using var damaged = new MemoryStream([0]);
        VerifyBadImage(context, damaged);
    }
    if (frame == 18)
    {
        callback = null;
        context.Unload();
    }
    var input = replay.Actions[index];
    int earned = callback?.Invoke((int)input.Action, input.Value) ?? 0;
    Console.WriteLine($"Frame {frame}: reward={earned}, hook={callback != null}");
}

static void VerifyBadImage(AssemblyLoadContext context, Stream damaged)
{
    try
    {
        context.LoadFromStream(damaged);
    }
    catch (BadImageFormatException)
    {
        return;
    }
    throw new InvalidOperationException("The CLR accepted the damaged replacement.");
}
