using System;
using System.Collections.Generic;

public static partial class SpanReferenceProbe
{
    public static void SpanIndexSingleValue()
    {
        byte[] digits = [0, 1, 0, 2, 0, 3];
        var middle = digits.AsSpan(1, 4);
        Console.WriteLine(middle.IndexOf((byte)0));
        Console.WriteLine(middle.LastIndexOf((byte)0));
        Console.WriteLine(((ReadOnlySpan<byte>)middle).IndexOf((byte)3));
        Console.WriteLine(((ReadOnlySpan<byte>)middle)[..0].IndexOf((byte)0));

        SearchValue?[] scores = [new(1), new(4), new(5), new(1), null];
        ReadOnlySpan<SearchValue?> view = scores;
        var needle = new SearchValue(2);
        Console.WriteLine(view.IndexOf(needle));
        Console.WriteLine(view.LastIndexOf(needle));
        Console.WriteLine(view.IndexOf(needle, EqualityComparer<SearchValue?>.Default));
        Console.WriteLine(view.LastIndexOf(needle, EqualityComparer<SearchValue?>.Default));
        Console.WriteLine(view.IndexOf((SearchValue?)null));
    }

    private sealed class SearchValue(int score) : IEquatable<SearchValue?>
    {
        private int Score { get; } = score;
        public bool Equals(SearchValue? other) => other != null && Score <= other.Score;
    }
}
