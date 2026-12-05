public static partial class ValidatedCases
{
    public static void ArrayCreateInstances()
    {
        Type element = typeof(int);
        var vector = Array.CreateInstance(element, 2);
        Console.WriteLine($"vector={vector.GetType() == typeof(int[])}/{vector.GetLength(0)}/{vector.GetValue(1)}");
        var matrix = Array.CreateInstance(element, 2, 3);
        Console.WriteLine($"matrix={matrix.GetType() == typeof(int[,])}/{matrix.GetLength(0)}/{matrix.GetLength(1)}");
        var cube = Array.CreateInstance(element, 2, 3, 4);
        Console.WriteLine($"cube={cube.GetType() == typeof(int[,,])}/{cube.GetLength(2)}");
        var fromIntegers = Array.CreateInstance(element, new int[] { 1, 2, 3, 4 });
        Console.WriteLine($"integers={fromIntegers.Rank}/{fromIntegers.GetLength(3)}/{fromIntegers.GetValue(new int[] { 0, 1, 2, 3 })}");
        var fromLongs = Array.CreateInstance(element, new long[] { 2, 1 });
        Console.WriteLine($"longs={fromLongs.Rank}/{fromLongs.GetLength(0)}/{fromLongs.GetLength(1)}");

        int[] lengths = [2, 3];
        int[] lowerBounds = [-1, 4];
        var shifted = Array.CreateInstance(element, lengths, lowerBounds);
        lengths[1] = 0;
        lowerBounds[0] = 0;
        Console.WriteLine($"shifted={shifted.GetLength(1)}/{shifted.GetLowerBound(0)}/{shifted.GetUpperBound(1)}");
        var shiftedEmpty = Array.CreateInstance(element, new int[] { 0 }, new int[] { 3 });
        Console.WriteLine($"shifted-empty={shiftedEmpty.GetLength(0)}/{shiftedEmpty.GetLowerBound(0)}/{shiftedEmpty.GetUpperBound(0)}");
        var lastIndex = Array.CreateInstance(element, new int[] { 2 }, new int[] { int.MaxValue - 1 });
        lastIndex.SetValue(89, int.MaxValue);
        Console.WriteLine($"max-index={lastIndex.GetUpperBound(0)}/{lastIndex.GetValue(int.MaxValue)}");
    }

    public static void ArrayCreateValidation()
    {
        Type element = typeof(int);
        ReportFailure("null-type", () => Array.CreateInstance(null!, 1));
        ReportFailure("null-lengths", () => Array.CreateInstance(element, (int[])null!));
        ReportFailure("null-long-lengths", () => Array.CreateInstance(element, (long[])null!));
        ReportFailure("null-bounds", () => Array.CreateInstance(element, new int[] { 1 }, null!));
        ReportFailure("negative-length", () => Array.CreateInstance(element, -1));
        ReportFailure("negative-second", () => Array.CreateInstance(element, 1, -1));
        ReportFailure("negative-third", () => Array.CreateInstance(element, 1, 1, -1));
        ReportFailure("negative-array-length", () => Array.CreateInstance(element, new int[] { 1, -1 }));
        ReportFailure("negative-long-length", () => Array.CreateInstance(element, new long[] { -1 }));
        ReportFailure("large-long-length", () => Array.CreateInstance(element, new long[] { (long)int.MaxValue + 1 }));
        ReportFailure("empty-rank", () => Array.CreateInstance(element, Array.Empty<int>()));
        ReportFailure("wrong-bounds-rank", () => Array.CreateInstance(element, new int[] { 1 }, new int[] { 0, 0 }));
        ReportFailure("upper-bound-overflow", () => Array.CreateInstance(element, new int[] { 2 }, new int[] { int.MaxValue }));
        ReportFailure("large-rank", () => Array.CreateInstance(element, new int[33]));
        ReportFailure("void-element", () => Array.CreateInstance(typeof(void), 1));
        ReportFailure("open-element", () => Array.CreateInstance(typeof(List<>), 1));
        ReportFailure("byref-like-element", () => Array.CreateInstance(typeof(Span<int>), 1));
    }

    public static void ArrayValueOverloads()
    {
        Array vector = new int[2];
        vector.SetValue(9, 0);
        vector.SetValue(19, 1L);
        Console.WriteLine($"vector={vector.GetValue(0)}/{vector.GetValue(1L)}");

        Array matrix = Array.CreateInstance(typeof(int), new int[] { 2, 3 }, new int[] { -1, 4 });
        matrix.SetValue((short)29, -1, 4);
        matrix.SetValue(39, 0L, 6L);
        Console.WriteLine($"matrix={matrix.GetValue(-1, 4)}/{matrix.GetValue(0L, 6L)}");

        Array cube = new int[2, 3, 4];
        cube.SetValue(49, 1, 0, 3);
        cube.SetValue(59, 0L, 2L, 1L);
        Console.WriteLine($"cube={cube.GetValue(1, 0, 3)}/{cube.GetValue(0L, 2L, 1L)}");

        Array rankFour = new int[2, 3, 4, 5];
        int[] first = [1, 0, 3, 1];
        long[] second = [0, 2, 1, 4];
        rankFour.SetValue(69, first);
        rankFour.SetValue(79, second);
        Console.WriteLine($"rank-four={rankFour.GetValue(first)}/{rankFour.GetValue(second)}");
    }

    public static void ArrayValueValidation()
    {
        Array vector = new int[1];
        Array matrix = new int[2, 3];
        ReportFailure("null-indices", () => matrix.GetValue((int[])null!));
        ReportFailure("null-long-indices", () => matrix.SetValue(5, (long[])null!));
        ReportFailure("wrong-rank-single", () => matrix.GetValue(0));
        ReportFailure("wrong-rank-double", () => vector.SetValue(5, 0, 0));
        ReportFailure("wrong-rank-triple", () => matrix.GetValue(0L, 0L, 0L));
        ReportFailure("wrong-rank-array", () => vector.GetValue(new int[] { 0, 0 }));
        ReportFailure("wrong-rank-long-array", () => matrix.SetValue(5, new long[] { 0 }));
        ReportFailure("below-bound", () => matrix.GetValue(-1, 0));
        ReportFailure("above-bound", () => vector.SetValue(5, 1));
        ReportFailure("large-first", () => vector.GetValue((long)int.MaxValue + 1));
        ReportFailure("large-second", () => matrix.SetValue(5, 0L, (long)int.MaxValue + 1));
        ReportFailure("large-third", () => matrix.GetValue(0L, 0L, (long)int.MinValue - 1));
        ReportFailure("large-long-index-list", () => matrix.SetValue(5, new long[] { 0, (long)int.MaxValue + 1 }));
        ReportFailure("wrong-element", () => vector.SetValue("wrong", 0));
        ReportFailure("dimension", () => matrix.GetLength(2));
    }

    public static void ArrayClone()
    {
        int[,] numbers = new int[2, 3];
        numbers[1, 2] = 42;
        var clonedNumbers = (int[,])numbers.Clone();
        numbers[1, 2] = 9;
        Console.WriteLine($"numbers={clonedNumbers[1, 2]}/{numbers[1, 2]}/{clonedNumbers.GetLength(1)}");
        ReportFailure("invalid-coordinate", () => _ = clonedNumbers[2, 0]);

        var payload = new Payload();
        var shifted = Array.CreateInstance(typeof(Payload), new int[] { 2, 3 }, new int[] { -1, 4 });
        shifted.SetValue(payload, 0, 6);
        var clonedShifted = (Array)shifted.Clone();
        shifted.SetValue(null, 0, 6);
        Console.WriteLine($"shifted={clonedShifted.GetLowerBound(0)}/{clonedShifted.GetUpperBound(1)}/{ReferenceEquals(clonedShifted.GetValue(0, 6), payload)}/{shifted.GetValue(0, 6) is null}");

        Payload[] vector = [payload];
        var clonedVector = (Payload[])vector.Clone();
        Console.WriteLine($"vector={ReferenceEquals(vector, clonedVector)}/{ReferenceEquals(vector[0], clonedVector[0])}");
    }
}
