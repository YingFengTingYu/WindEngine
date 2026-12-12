namespace WindEngine.Fonts.OpenType;

internal sealed partial class FontVariations
{
    // Resolve variable paint fields once per instance, in their stored integer units.
    private byte[] InstancePaints(FontTable t)
    {
        byte[] output = t.Bytes.ToArray();
        var store = t.Slice(t.U32(30));
        var map = t.U32(26) == 0 ? default : t.Slice(t.U32(26));
        HashSet<int> paints = [], lines = [], transforms = [], boxes = [];
        int Offset24(int at) => t.U8(at) << 16 | t.U16(at + 1);
        int Delta(uint index)
        {
            if (index == uint.MaxValue) return 0;
            var (outer, inner) = map.Empty ? ((int)(index >> 16), (int)(index & 65535)) : DeltaIndex(map, checked((int)index));
            return Round(ItemDelta(store, outer, inner));
        }
        void Values(int at, int count, uint first, bool wide = false, int radii = 0)
        {
            if (first == uint.MaxValue) return;
            for (int i = 0; i < count; i++)
            {
                int delta = Delta(checked(first + (uint)i));
                if (wide)
                {
                    int fixedValue = unchecked((int)t.Tag(at + 4*i));
                    U32(output, at + 4*i, unchecked((uint)checked(fixedValue + delta)));
                }
                else if ((radii & (1 << i)) != 0)
                    U16(output, at + 2*i, Math.Clamp(t.U16(at + 2*i) + delta, 0, 65535));
                else
                    I16(output, at + 2*i, Math.Clamp(t.I16(at + 2*i) + delta, short.MinValue, short.MaxValue));
            }
        }
        void Paint(int at, int depth)
        {
            if (depth > 64) throw new InvalidDataException("COLR paint graph nesting limit.");
            if (!paints.Add(at)) return;
            int format = t.U8(at);
            if (format is 10 or >= 12 and <= 32) Paint(at + Offset24(at + 1), depth + 1);
            if (format == 32) Paint(at + Offset24(at + 5), depth + 1);
            if (format == 3) Values(at + 3, 1, t.Tag(at + 5));
            if (format is 5 or 7 or 9)
            {
                int fields = format == 9 ? 4 : 6;
                Values(at + 4, fields, t.Tag(at + 4 + 2*fields), radii: format == 7 ? 36 : 0);
                int line = at + Offset24(at + 1);
                if (!lines.Add(line)) return;
                for (int i = 0; i < t.U16(line + 1); i++)
                {
                    int stop = line + 3 + 10*i;
                    uint first = t.Tag(stop + 6);
                    if (first == uint.MaxValue) continue;
                    Values(stop, 1, first);
                    Values(stop + 4, 1, checked(first + 1));
                }
            }
            if (format == 13)
            {
                int transform = at + Offset24(at + 4);
                if (transforms.Add(transform)) Values(transform, 6, t.Tag(transform + 24), true);
            }
            if (format is >= 15 and <= 31 && (format & 1) != 0)
            {
                int n = format switch { 19 or 31 => 4, 23 or 27 => 3, 21 or 25 => 1, _ => 2 };
                Values(at + 4, n, t.Tag(at + 4 + 2*n));
            }
        }

        int bases = t.U32(14), layers = t.U32(18), clips = t.U32(22);
        if (bases != 0)
            for (int i = 0; i < t.U32(bases); i++) Paint(bases + t.U32(bases + 6 + 6*i), 0);
        if (layers != 0)
            for (int i = 0; i < t.U32(layers); i++) Paint(layers + t.U32(layers + 4 + 4*i), 0);
        if (clips != 0)
            for (int i = 0; i < t.U32(clips + 1); i++)
            {
                int box = clips + Offset24(clips + 9 + 7*i);
                if (t.U8(box) == 2 && boxes.Add(box)) Values(box + 1, 4, t.Tag(box + 9));
            }
        U32(output, 26, 0); U32(output, 30, 0);
        return output;
    }
}
