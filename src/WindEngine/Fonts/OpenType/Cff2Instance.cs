using System.Buffers.Binary;
using System.Text;

namespace WindEngine.Fonts.OpenType;

// Resolve CFF2 blends and subroutines before handing the resulting cubic paths to the Type 2 rasterizer.
internal sealed partial class Cff2Instance
{
    private readonly FontTable select;
    private readonly FontTable[] chars, globals;
    private readonly (FontTable[] Subrs, int RegionSet)[] dictionaries;
    private readonly float[][] scalars;

    internal Cff2Instance(FontTable font, float[] coordinates)
    {
        if (font.U8(0) != 2) throw new InvalidDataException("Invalid CFF2 header.");
        int top = font.U8(2), size = font.U16(3);
        var dict = Dict(new(font.Bytes.Slice(top, size)));
        globals = ReadIndex(font.Slice(top + size));
        chars = ReadIndex(font.Slice(dict[17][0]));
        select = dict.TryGetValue(1237, out var fd) ? font.Slice(fd[0]) : default;
        scalars = dict.TryGetValue(24, out var vstore) ? Regions(font.Slice(vstore[0] + 2), coordinates) : [];
        var fds = ReadIndex(font.Slice(dict[1236][0]));
        dictionaries = new (FontTable[], int)[fds.Length];
        for (int i = 0; i < fds.Length; i++)
        {
            var privateInfo = Dict(fds[i]).GetValueOrDefault(18);
            var local = privateInfo == null ? [] : Dict(new(font.Bytes.Slice(privateInfo[1], privateInfo[0])));
            var subrs = local.TryGetValue(19, out var sub) ? ReadIndex(font.Slice(privateInfo[1] + sub[0])) : [];
            dictionaries[i] = (subrs, local.GetValueOrDefault(22)?[0] ?? 0);
        }
    }

    private static float[][] Regions(FontTable store, float[] coordinates)
    {
        var regions = store.Slice(store.U32(2));
        int axes = regions.U16(0);
        if (axes != coordinates.Length) throw new InvalidDataException("CFF2 variation axis count mismatch.");
        var result = new float[store.U16(6)][];
        for (int i = 0; i < result.Length; i++)
        {
            var items = store.Slice(store.U32(8 + 4 * i));
            var row = result[i] = new float[items.U16(4)];
            for (int k = 0; k < row.Length; k++)
            {
                int at = 4 + items.U16(6 + 2 * k) * axes * 6;
                float scalar = 1;
                for (int a = 0; a < axes; a++, at += 6)
                    scalar *= FontVariations.Factor(coordinates[a], regions.I16(at) / 16384f,
                        regions.I16(at + 2) / 16384f, regions.I16(at + 4) / 16384f);
                row[k] = scalar;
            }
        }
        return result;
    }

    private static FontTable[] ReadIndex(FontTable index)
    {
        int n = index.U32(0);
        if (n == 0) return [];
        int width = index.U8(4);
        if (width is < 1 or > 4 || n > (index.Length - 5) / width - 1)
            throw new InvalidDataException("Invalid CFF2 INDEX.");
        int data = 5 + (n + 1) * width - 1;
        int Offset(int i)
        {
            int value = 0;
            for (int k = 0; k < width; k++) value = checked(value * 256 + index.U8(5 + i * width + k));
            return value;
        }
        var entries = new FontTable[n];
        int start = Offset(0);
        for (int i = 0; i < n; i++)
        {
            int end = Offset(i + 1);
            entries[i] = new(index.Bytes.Slice(checked(data + start), end - start));
            start = end;
        }
        return entries;
    }

    private static Dictionary<int, int[]> Dict(FontTable data)
    {
        var result = new Dictionary<int, int[]>();
        var args = new List<int>();
        for (int at = 0; at < data.Length;)
        {
            int b = data.U8(at++);
            if (b == 30)
            {
                int pair;
                do { pair = data.U8(at++); } while ((pair & 15) != 15 && pair >> 4 != 15);
                args.Add(0); // Only integer offsets and variation-store indices are consumed here.
            }
            else if (b == 29) { args.Add(unchecked((int)data.Tag(at))); at += 4; }
            else if (b == 28 || b >= 32) args.Add((int)Number(data, ref at, b));
            else
            {
                int key = b == 12 ? 1200 + data.U8(at++) : b;
                result[key] = args.ToArray();
                args.Clear();
            }
        }
        return result;
    }

    private static float Number(FontTable data, ref int at, int b)
    {
        if (b == 28) { at += 2; return data.I16(at - 2); }
        if (b == 255) { at += 4; return unchecked((int)data.Tag(at - 4)) / 65536f; }
        if (b < 247) return b - 139;
        return b < 251 ? (b - 247) * 256 + data.U8(at++) + 108 : -(b - 251) * 256 - data.U8(at++) - 108;
    }

    private int DictionaryFor(int glyph)
    {
        if (select.Empty) return 0;
        int format = select.U8(0);
        if (format == 0) return select.U8(glyph + 1);
        if (format is not (3 or 4)) throw new InvalidDataException("Invalid CFF2 FDSelect.");
        bool wide = format == 4;
        int lo = 0, hi = wide ? select.U32(1) : select.U16(1);
        int At(int i) => (wide ? 5 : 3) + i * (wide ? 6 : 3);
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) / 2, at = At(mid);
            if ((wide ? select.U32(at) : select.U16(at)) <= glyph) lo = mid; else hi = mid;
        }
        return wide ? select.U16(At(lo) + 4) : select.U8(At(lo) + 2);
    }

    internal byte[] Build(int glyphCount)
    {
        if (glyphCount == 0 || chars.Length != glyphCount) throw new InvalidDataException("Invalid CFF2 glyph count.");
        var glyphs = new byte[glyphCount][];
        long total = 0;
        for (int i = 0; i < glyphCount; i++)
        {
            var dict = dictionaries[DictionaryFor(i)];
            glyphs[i] = new CharString(globals, dict.Subrs, scalars, dict.RegionSet).Expand(chars[i]);
            total += glyphs[i].Length;
            if (total > 64 * 1024 * 1024) throw new InvalidDataException("CFF2 instance too large.");
        }
        byte[] name = Index(["Instance"u8.ToArray()]);
        byte[] strings = Index(Enumerable.Range(391, Math.Max(0, glyphCount - 391))
            .Select(i => Encoding.ASCII.GetBytes("gid" + i)).ToArray());
        // Use SID=GID in the generated internal CFF1 font and preserve every external glyph index.
        byte[] charset = glyphCount == 1 ? [0] : [2, 0, 1, (byte)((glyphCount - 2) >> 8), (byte)(glyphCount - 2)];
        byte[] top = new byte[12];
        top[0] = top[6] = 29; top[5] = 15; top[11] = 17;
        int at = 4 + name.Length + Index([top]).Length + strings.Length + 2;
        BinaryPrimitives.WriteInt32BigEndian(top.AsSpan(1), at);
        BinaryPrimitives.WriteInt32BigEndian(top.AsSpan(7), at + charset.Length);
        using var result = new MemoryStream();
        result.Write([1, 0, 4, 4]); result.Write(name); result.Write(Index([top]));
        result.Write(strings); result.Write([0, 0]); result.Write(charset); result.Write(Index(glyphs));
        return result.ToArray();
    }

    private static byte[] Index(byte[][] entries)
    {
        if (entries.Length == 0) return [0, 0];
        int header = checked(3 + (entries.Length + 1) * 4);
        byte[] data = new byte[checked(header + entries.Sum(e => e.Length))];
        BinaryPrimitives.WriteUInt16BigEndian(data, checked((ushort)entries.Length));
        data[2] = 4;
        int pos = header;
        for (int i = 0; i <= entries.Length; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(3 + 4 * i), 1 + pos - header);
            if (i == entries.Length) break;
            entries[i].CopyTo(data, pos); pos += entries[i].Length;
        }
        return data;
    }
}
