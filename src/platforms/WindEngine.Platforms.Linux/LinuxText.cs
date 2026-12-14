namespace WindEngine.Platforms.Linux;

// The portable platform can be loaded with either portable or modern Core.
// Do not depend on Core's netstandard-only PortableRune types here.
internal static class LinuxText
{
    internal static bool IsScalar(int value) =>
        (uint)value <= 0x10FFFF && value is not (>= 0xD800 and <= 0xDFFF);

    internal static int CountScalars(ReadOnlySpan<char> text)
    {
        int count = 0;
        for (int i = 0; i < text.Length; i++, count++)
            if (char.IsHighSurrogate(BclCompat.ReadAt(text, i)) && i + 1 < text.Length &&
                char.IsLowSurrogate(BclCompat.ReadAt(text, i + 1)))
                i++;
        return count;
    }

    internal static IEnumerable<int> EnumerateScalars(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsSurrogatePair(text, i))
            {
                yield return char.ConvertToUtf32(text, i);
                i++;
            }
            else
                yield return char.IsSurrogate(text[i]) ? 0xFFFD : text[i];
        }
    }
}
