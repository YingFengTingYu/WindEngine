using WindEngine.Mod;

internal static class Program
{
    private static void Main() => Console.WriteLine(Award(10));

    [ModCallback("dependency-dispatch")]
    public static int Award(int points) => Bonus(points).GetAwaiter().GetResult();

    private static async Task<int> Bonus(int points)
    {
        await Task.Yield();
        return points + 7;
    }
}
