global using WindEngine.Compatibility;

#if NETSTANDARD2_1
namespace WindEngine.Audio.Interactive;

internal static class RandomExtensions
{
    internal static long NextInt64(this Random random, long max) => random.NextInt64(0, max);
    internal static long NextInt64(this Random random, long min, long max)
    {
        if (max < min) throw new ArgumentOutOfRangeException(nameof(max));
        if (max == min) return min;
        // All authored ranges and playlist weights are non-negative spans of at most 63 bits.
        ulong count = (ulong)(max - min);
        ulong mask = count - 1;
        for (int shift = 1; shift < 64; shift *= 2) mask |= mask >> shift;
        ulong sample;
        do
        {
            sample = ((ulong)random.Next(1 << 21) << 42 | (ulong)random.Next(1 << 21) << 21 |
                (uint)random.Next(1 << 21)) & mask;
        } while (sample >= count);
        return min + (long)sample;
    }
}
#endif
