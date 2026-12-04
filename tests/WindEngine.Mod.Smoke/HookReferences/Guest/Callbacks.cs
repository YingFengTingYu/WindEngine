using WindEngine.Mod;

internal static class Callbacks
{
    [ModCallback("score")]
    public static int Score(ref int points, out string? label, int mode)
    {
        points += 10;
        label = "dll";
        if (mode == 2)
        {
            return points;
        }
        if (mode == 7)
        {
            throw new InvalidOperationException("dll failure");
        }

        int result = (int)ModApi.Proceed()!;
        points += 20;
        label += "-dll";
        return result + 20;
    }

    [ModCallback("alias")]
    public static int Alias(out int first, ref int second)
    {
        first = second + 10;
        if (first != second)
        {
            throw new InvalidOperationException("DLL callback lost reference aliasing.");
        }
        return (int)ModApi.Proceed()!;
    }

    [ModCallback("wide")]
    public static void Wide(ref long points) => points += 1;
}
