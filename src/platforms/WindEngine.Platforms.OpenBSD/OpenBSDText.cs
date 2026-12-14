namespace WindEngine.Platforms.OpenBSD;

// Use the same UTF-16 scalar semantics on every target without exposing the
// private portable Core Rune type when this assembly uses Core's modern asset.
internal static class OpenBSDText
{
    internal static bool IsScalar(int value) => (uint)value <= 0x10FFFF && value is not (>= 0xD800 and <= 0xDFFF);

    internal static int CountScalars(ReadOnlySpan<char> value)
    {
        int count = 0;
        bool high = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = BclCompat.ReadAt(value, i);
            if (!high || !char.IsLowSurrogate(c)) count++;
            high = char.IsHighSurrogate(c);
        }
        return count;
    }

    internal static IEnumerable<int> Scalars(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char first = value[i];
            if (char.IsHighSurrogate(first) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                yield return char.ConvertToUtf32(first, value[++i]);
            else
                yield return char.IsSurrogate(first) ? 0xFFFD : first;
        }
    }
}
