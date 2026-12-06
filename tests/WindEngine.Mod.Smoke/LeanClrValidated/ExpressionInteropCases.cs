public static partial class ValidatedCases
{
    public static void LanguageArgumentRangeGuards()
    {
        ArgumentOutOfRangeException.ThrowIfZero(1);
        ArgumentOutOfRangeException.ThrowIfNegative(0);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(1);
        ArgumentOutOfRangeException.ThrowIfEqual(1, 2);
        ArgumentOutOfRangeException.ThrowIfNotEqual(2, 2);
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfZero(0, "score"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfNegative(-7L, "laps"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfNegativeOrZero(-0.0d, "delta"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfEqual(7, 7, "same"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfNotEqual<string?>(null, "finish", "phase"));
    }

    private static void PrintRangeFailure(Action action)
    {
        try
        {
            action();
            Console.WriteLine("returned");
        }
        catch (ArgumentOutOfRangeException error)
        {
            Console.WriteLine($"guard={error.ParamName}/{error.ActualValue}");
        }
    }

    public static void LanguageArrayConverter()
    {
        var token = new Payload();
        PrizeSlot[] source = [new(7, token), new(9, null)];
        int calls = 0;
        PrizeSlot[] result = Array.ConvertAll(source, prize =>
        {
            calls++;
            prize.Score *= 2;
            return prize;
        });
        Console.WriteLine($"conversion={calls}/{result[0].Score}/{result[1].Score}/{source[0].Score}/{ReferenceEquals(token, result[0].Token)}");
        object[] covariant = new string[] { "coin", "lap" };
        int[] lengths = Array.ConvertAll(covariant, value => ((string)value).Length);
        Console.WriteLine($"lengths={lengths[0]}/{lengths[1]}");
        Console.WriteLine($"empty={Array.ConvertAll(Array.Empty<int>(), value => value.ToString()).Length}");
        ReportFailure("missing-array", () => Array.ConvertAll<int, string>(null!, null!));
        ReportFailure("missing-converter", () => Array.ConvertAll<int, string>([1], null!));
    }
}
