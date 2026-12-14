using WindEngine.Text.HitTesting;
using System.Text;
using WindEngine.Graphics.Drawing;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Layout;

internal readonly record struct TextColorChange(int Start, Color Color)
{
    internal static int Find(ReadOnlySpan<TextColorChange> changes, int offset)
    {
        int lo = 0, hi = changes.Length;
        while (lo + 1 < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (BclCompat.ReadAt(changes,mid).Start <= offset) lo = mid;
            else hi = mid;
        }
        return lo;
    }

    internal static FRect Clip(FRect clip, float origin, float scale, bool rtl, TextHitMap map,
        int start, int end, int from, int to)
    {
        int left = rtl ? to : from, right = rtl ? from : to;
        double min = (rtl ? left < end : left > start) ? Math.Max(clip.X, origin + map.StyleEdgeX(left) * scale) : clip.X;
        double max = clip.X + clip.Width;
        if (rtl ? right > start : right < end) max = Math.Min(max, origin + map.StyleEdgeX(right) * scale);
        return new(min, clip.Y, Math.Max(0, max - min), clip.Height);
    }
}

internal readonly record struct ColoredText(string Text, TextColorChange[] Colors, int VisibleLimit)
{
    internal static ColoredText Parse(string source, int maxChars, Color original, Color reset, bool allowTags)
    {
        var plain = new StringBuilder(source.Length);
        var colors = new List<TextColorChange> { new(0, original) };
        int limit = 0;
        for (int i = 0; i < source.Length;)
        {
            if (allowTags && source[i] == '^')
            {
                if (i + 1 < source.Length && source[i + 1] == '^') i++;
                else if (i <= source.Length - 8 && source[i + 7] == '^')
                {
                    var tag = source.AsSpan(i + 1, 6);
                    bool restore = tag.SequenceEqual("oldclr");
                    int rgb = 0;
                    if (restore || int.TryParse(tag, System.Globalization.NumberStyles.AllowHexSpecifier,
                        System.Globalization.CultureInfo.InvariantCulture, out rgb))
                    {
                        var change = new TextColorChange(plain.Length, restore ? reset : new Color(rgb, original.Alpha));
                        if (colors[^1].Start == change.Start) colors[^1] = change;
                        else colors.Add(change);
                        i += 8;
                        continue;
                    }
                }
            }
            plain.Append(source[i++]);
            if (maxChars < 0 || i <= maxChars) limit = plain.Length;
        }
        string text = plain.ToString();
        if (limit < text.Length)
        {
            int[] stops = UnicodeBreaks.Starts(text);
            int at = Array.BinarySearch(stops, limit);
            if (at < 0) limit = stops[~at - 1];
        }
        return new(text, colors.ToArray(), limit);
    }
}
