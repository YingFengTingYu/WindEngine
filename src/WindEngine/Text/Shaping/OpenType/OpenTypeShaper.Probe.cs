using WindEngine.Fonts.OpenType;

namespace WindEngine.Text.Shaping.OpenType;

internal sealed partial class OpenTypeShaper
{
    internal bool WouldSubstitute(string name, int first, int second, bool zeroContext = true) =>
        WouldSubstitute(name, [first, second], zeroContext);

    // Legacy script tags can consider a contextual rule without the surrounding glyphs.
    internal bool WouldSubstitute(string name, ReadOnlySpan<int> input, bool zeroContext = true)
    {
        if (positioning || lang.Empty || input.IsEmpty || input.Contains(0) ||
            settings?.Number(name) == 0 && !ranges.Includes(name) && name != RequiredFeature) return false;
        uint tag = OpenTypeTables.Tag(name);
        for (int i = -1; i < lang.U16(4); i++)
        {
            int index = i < 0 ? lang.U16(2) : lang.U16(6 + i * 2);
            if (index >= features.U16(0) || features.Tag(2 + 6 * index) != tag) continue;
            var feature = font.Feature(features, index, false);
            for (int k = 0; k < feature.U16(2); k++)
            {
                var lookup = Lookup(feature.U16(4 + 2 * k));
                if (lookup.Empty) continue;
                for (int subtable = 0; subtable < lookup.U16(4); subtable++)
                {
                    int type = lookup.U16(0);
                    var sub = lookup.Offset(6 + 2 * subtable);
                    if (sub.Empty) continue;
                    if (type == 7)
                    {
                        type = sub.U16(2);
                        sub = sub.Slice(sub.U32(4));
                    }
                    if (type == 4 && LigatureMatches(sub, input) || type is 5 or 6 &&
                        ContextMatches(sub, type == 6, input, zeroContext)) return true;
                }
            }
        }
        return false;
    }

    private static bool LigatureMatches(FontTable sub, ReadOnlySpan<int> input)
    {
        int index = sub.Offset(2).Coverage(BclCompat.ReadAt(input,0));
        if (index < 0) return false;
        var set = sub.Offset(6 + 2 * index);
        for (int i = 0; i < set.U16(0); i++)
        {
            var ligature = set.Offset(2 + 2 * i);
            if (ligature.U16(2) != input.Length) continue;
            int component = 1;
            while (component < input.Length && ligature.U16(2 + 2 * component) == BclCompat.ReadAt(input,component)) component++;
            if (component == input.Length) return true;
        }
        return false;
    }

    private static bool ContextMatches(FontTable sub, bool chained, ReadOnlySpan<int> input, bool zeroContext)
    {
        int format = sub.U16(0);
        if (format == 3)
        {
            int backtrack = chained ? sub.U16(2) : 0;
            int at = chained ? 4 + 2 * backtrack : 2;
            if (sub.U16(at) != input.Length ||
                chained && zeroContext && (backtrack != 0 || sub.U16(at + 2 + 2 * input.Length) != 0)) return false;
            at += chained ? 2 : 4;
            for (int i = 0; i < input.Length; i++)
                if (sub.Offset(at + 2 * i).Coverage(BclCompat.ReadAt(input,i)) < 0) return false;
            return true;
        }
        if (format is not (1 or 2)) return false;
        int index = sub.Offset(2).Coverage(BclCompat.ReadAt(input,0)), header = 4;
        if (index < 0) return false;
        FontTable classes = default;
        if (format == 2)
        {
            classes = sub.Offset(chained ? 6 : 4);
            index = classes.Class(BclCompat.ReadAt(input,0));
            header = chained ? 10 : 6;
        }
        if (index >= sub.U16(header)) return false;
        var set = sub.Offset(header + 2 + 2 * index);
        if (set.Empty) return false;
        for (int i = 0; i < set.U16(0); i++)
        {
            var rule = set.Offset(2 + 2 * i);
            int backtrack = chained ? rule.U16(0) : 0;
            int at = chained ? 2 + 2 * backtrack : 0;
            if (rule.U16(at) != input.Length || chained && zeroContext &&
                (backtrack != 0 || rule.U16(at + 2 * input.Length) != 0)) continue;
            at += chained ? 2 : 4;
            int glyph = 1;
            for (; glyph < input.Length; glyph++, at += 2)
                if (rule.U16(at) != (format == 2 ? classes.Class(BclCompat.ReadAt(input,glyph)) : BclCompat.ReadAt(input,glyph))) break;
            if (glyph == input.Length) return true;
        }
        return false;
    }
}
