public static partial class ValidatedCases
{
    public static void LanguageArgumentOrderingGuards()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(2, 2);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(3, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(2, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(1, 2);
        Console.WriteLine("within-bounds");

        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfLessThan(1, 2, "min"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(2L, 2L, "exclusive-min"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfGreaterThan(3M, 2M, "max"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(double.NaN, double.NaN, "nan"));

        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual<string>("lap", "score");
        ReportFailure("null-receiver", () => ArgumentOutOfRangeException.ThrowIfLessThan<string>(null!, "lap"));
        PrintRangeFailure(() => ArgumentOutOfRangeException.ThrowIfGreaterThan<string>("lap", null!, "null-limit"));

        var start = new MutableRangeValue(4);
        try
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(start, new MutableRangeValue(6));
        }
        catch (ArgumentOutOfRangeException error)
        {
            Console.WriteLine($"struct={error.ParamName}/{((MutableRangeValue)error.ActualValue!).Value}/{start.Value}");
        }

        var marker = new NullLastRangeValue();
        try
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(marker, null!);
        }
        catch (ArgumentOutOfRangeException error)
        {
            Console.WriteLine($"reference={ReferenceEquals(marker, error.ActualValue)}/{marker.Calls}");
        }
    }

    private struct MutableRangeValue(int value) : IComparable<MutableRangeValue>
    {
        public int Value = value;

        int IComparable<MutableRangeValue>.CompareTo(MutableRangeValue other)
        {
            Value += 4;
            return Value - other.Value;
        }
    }

    private sealed class NullLastRangeValue : IComparable<NullLastRangeValue>
    {
        public int Calls { get; private set; }

        public int CompareTo(NullLastRangeValue? other)
        {
            Calls++;
            return other is null ? -1 : 0;
        }
    }
}
