using WindEngine.Mod;

internal static class ResultHookCallback
{
    [ModCallback("async.award")]
    public static int Award(int points) => (int)ModApi.Proceed()! + 2;
}
