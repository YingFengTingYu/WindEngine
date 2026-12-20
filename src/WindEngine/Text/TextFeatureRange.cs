#nullable enable annotations
using WindEngine.Fonts;

namespace WindEngine.Text;

/// <summary>OpenType feature value for a half-open range of original UTF-16 offsets.
/// A grapheme takes the value at its first offset. Later entries override earlier ones for the same tag.</summary>
public readonly record struct TextFeatureRange(string Tag, int Value, int Start, int Length);

internal readonly struct TextFeatureSlice : IEquatable<TextFeatureSlice>
{
    private readonly TextFeatureRange[] ranges;
    private readonly int start, length;
    internal bool Empty => ranges == null;
    internal ReadOnlySpan<TextFeatureRange> Entries => ranges;

    private TextFeatureSlice(TextFeatureRange[] ranges, int start, int length) =>
        (this.ranges, this.start, this.length) = (ranges, start, length);

    internal static TextFeatureSlice Create(IReadOnlyList<TextFeatureRange> features, int textLength)
    {
        if (features == null || features.Count == 0) return default;
        var snapshot = features.ToArray();
        foreach (var feature in snapshot)
        {
            FontFeatureSettings.ValidateTag(feature.Tag);
            if (feature.Value < 0 || (uint)feature.Start > textLength || (uint)feature.Length > textLength - feature.Start)
                throw new ArgumentOutOfRangeException(nameof(features), "Invalid feature value or UTF-16 source range.");
        }
        return new(snapshot, 0, textLength);
    }

    internal TextFeatureSlice Window(int offset, int count)
    {
        if (Empty || offset >= length || count <= 0) return default;
        int begin = start + offset, size = Math.Min(count, length - offset);
        foreach (var range in ranges)
            if (range.Length > 0 && range.Start < begin + size && range.Start + range.Length > begin)
                return new(ranges, begin, size);
        return default;
    }

    public bool Equals(TextFeatureSlice other) => start == other.start && length == other.length &&
        (ReferenceEquals(ranges, other.ranges) || Entries.SequenceEqual(other.Entries));

    public override bool Equals(object? obj) => obj is TextFeatureSlice other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(start, length, Entries.Length);

    internal bool Includes(string tag)
    {
        if (!Empty) foreach (var range in ranges)
            if (range.Tag == tag && range.Length > 0 && range.Start < start + length && range.Start + range.Length > start) return true;
        return false;
    }

    internal int Value(string tag, int offset, int fallback)
    {
        if (!Empty && (uint)offset < length)
            for (int i = ranges.Length - 1; i >= 0; i--)
            {
                var range = ranges[i];
                if (range.Tag == tag && (uint)(start + offset - range.Start) < range.Length) return range.Value;
            }
        return fallback;
    }
}
