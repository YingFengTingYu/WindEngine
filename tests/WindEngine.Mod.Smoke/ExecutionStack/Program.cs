using System.Runtime.CompilerServices;

public static class StackCases
{
    public static void Main(string[] args)
    {
        if (args is [nameof(Deep)]) Deep();
        else throw new ArgumentException("Unknown execution stack case.");
    }

    public static void Deep() => Console.WriteLine(Count(225));

    public static void Excessive() => Console.WriteLine(Count(1_000));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Count(int remaining) => remaining == 0 ? 0 : Count(remaining - 1) + 1;
}
