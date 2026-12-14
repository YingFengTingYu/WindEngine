using System.Text;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.HitTesting;

internal readonly ref struct ClusterCaretRanges
{
    private readonly ReadOnlySpan<int> starts;
    private readonly int end;
    private readonly bool[] hidden;
    internal int VisibleCount { get; }
    internal int VisibleLength { get; }

    internal ClusterCaretRanges(ReadOnlySpan<char> text, ReadOnlySpan<int> starts, int end)
    {
        this.starts = starts;
        this.end = end;
        int visible = starts.Length, length = end - BclCompat.ReadAt(starts,0);
        if (starts.Length > 1)
            for (int i = 0; i < starts.Length; i++)
            {
                int limit = EndAt(i);
                if (!IsIgnorableGrapheme(text[BclCompat.ReadAt(starts,i)..limit])) continue;
                (hidden ??= new bool[starts.Length])[i] = true;
                visible--;
                length -= limit - BclCompat.ReadAt(starts,i);
            }
        // Keep the full span when shaping explicitly painted an all-ignorable group.
        if (visible == 0) hidden = null;
        VisibleCount = visible == 0 ? starts.Length : visible;
        VisibleLength = visible == 0 ? end - BclCompat.ReadAt(starts,0) : length;
    }

    private int EndAt(int i) => i + 1 < starts.Length ? BclCompat.ReadAt(starts,i + 1) : end;

    internal void Append(List<TextCell> cells, int offset, float left, float right, bool rtl, float[] stops)
    {
        int count = VisibleCount;
        float step = (right - left) / count;
        int before = 0;
        for (int i = 0; i < starts.Length; i++)
        {
            int after = hidden?[i] == true ? before : before + 1;
            int first = rtl ? count - after : before, last = rtl ? count - before : after;
            cells.Add(new(offset + BclCompat.ReadAt(starts,i), offset + EndAt(i), Position(first), Position(last), rtl));
            before = after;
        }

        float Position(int index) => stops?[index] ?? (index == count ? right : left + index * step);
    }
    internal static bool IsIgnorableGrapheme(ReadOnlySpan<char> text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (!UnicodeTextData.DefaultIgnorable(rune.Value)) return false;
        return true;
    }

}
