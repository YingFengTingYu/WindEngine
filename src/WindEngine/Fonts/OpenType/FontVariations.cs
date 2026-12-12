using System.Buffers.Binary;
using System.Numerics;
using WindEngine.Resources;

namespace WindEngine.Fonts.OpenType;

// Instantiate a glyf/gvar face before handing its ordinary outlines to the managed rasterizer.
internal sealed partial class FontVariations
{
    private readonly OpenTypeTables tables;
    private readonly float[] coordinates;
    private readonly FontTable variations;
    private static readonly string[] InstanceOnly = ["fvar", "avar", "gvar", "HVAR", "VVAR", "MVAR", "cvar", "STAT", "DSIG"];

    internal static byte[] Instantiate(FontAsset asset, IReadOnlyDictionary<string, float> axes, out float[] location,
        out TrueTypePhantomPoints[] phantoms) => Instantiate(asset, axes, out location, out phantoms, out _);

    internal static byte[] Instantiate(FontAsset asset, IReadOnlyDictionary<string, float> axes, out float[] location,
        out TrueTypePhantomPoints[] phantoms, out bool cff2Outlines)
    {
        int face = SfntDirectory.ValidateFont(asset.Bytes.Span, asset.FaceIndex);
        var instance = new FontVariations(new(asset.Bytes, face), axes);
        location = instance.coordinates;
        phantoms = null;
        cff2Outlines = !instance.tables["CFF2"].Empty;
        return instance.coordinates.All(c => c == 0) ? null : instance.Build(out phantoms);
    }
    internal static byte[] DefaultCff2(OpenTypeTables tables) => new FontVariations(tables).BuildCff2();
    private FontVariations(OpenTypeTables tables)
    {
        this.tables = tables;
        coordinates = new float[tables["fvar"].Empty ? 0 : tables["fvar"].U16(8)];
    }

    private FontVariations(OpenTypeTables tables, IReadOnlyDictionary<string, float> axes)
    {
        this.tables = tables;
        var fvar = tables["fvar"];
        if (fvar.Empty) throw new InvalidDataException("The selected font does not declare variation axes.");
        int count = fvar.U16(8), axisSize = fvar.U16(10);
        coordinates = new float[count];
        var known = new HashSet<string>(StringComparer.Ordinal);
        var avar = tables["avar"];
        int map = 8;
        for (int i = 0; i < count; i++)
        {
            int at = fvar.U16(4) + i * axisSize;
            string tag = System.Text.Encoding.ASCII.GetString(fvar.Bytes.Span.Slice(at, 4));
            known.Add(tag);
            float min = Fixed(fvar, at + 4), normal = Fixed(fvar, at + 8), max = Fixed(fvar, at + 12);
            float value = Math.Clamp(axes.GetValueOrDefault(tag, normal), min, max);
            float c = value == normal ? 0 : (value - normal) / (value < normal ? normal - min : max - normal);
            if (!avar.Empty)
            {
                int points = avar.U16(map);
                for (int k = 1; k < points; k++)
                {
                    float a = F2(avar, map + 2 + 4 * (k - 1)), b = F2(avar, map + 2 + 4 * k);
                    if (a == b || c < a || c > b) continue;
                    float left = F2(avar, map + 4 + 4 * (k - 1)), right = F2(avar, map + 4 + 4 * k);
                    c = left + (right - left) * ((c - a) / (b - a));
                    break;
                }
                map += 2 + 4 * points;
            }
            coordinates[i] = c;
        }
        if (!avar.Empty && avar.U16(0) == 2 && avar.U32(map + 4) != 0)
        {
            var store = avar.Slice(avar.U32(map + 4));
            var indices = avar.U32(map) == 0 ? default : avar.Slice(avar.U32(map));
            // Each axis delta is evaluated at the same location, before any axis delta is applied.
            var adjusted = new float[count];
            for (int i = 0; i < count; i++)
            {
                var (outer, inner) = indices.Empty ? (0, i) : DeltaIndex(indices, i);
                float delta = ItemDelta(store, outer, inner);
                float position = MathF.Floor(coordinates[i] * 16384 + .5f) + MathF.Floor(delta + .5f);
                adjusted[i] = Math.Clamp(position / 16384, -1, 1);
            }
            coordinates = adjusted;
        }
        foreach (var (tag, value) in axes)
            if (!known.Contains(tag) || !float.IsFinite(value)) throw new ArgumentException("Invalid variation axis: " + tag);
        variations = tables["gvar"];
    }

    private static float Fixed(FontTable t, int at) => unchecked((int)t.Tag(at)) / 65536f;
    private static float F2(FontTable t, int at) => t.I16(at) / 16384f;
    private static int Round(float x) => checked((int)MathF.Round(x, MidpointRounding.AwayFromZero));
    private static void U16(Span<byte> bytes, int at, int value) => BinaryPrimitives.WriteUInt16BigEndian(bytes[at..], checked((ushort)value));
    private static void I16(Span<byte> bytes, int at, int value) => BinaryPrimitives.WriteInt16BigEndian(bytes[at..], checked((short)value));
    private static void U32(Span<byte> bytes, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(bytes[at..], value);
    private static void Word(Stream s, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, unchecked((ushort)value));
        s.Write(bytes);
    }

    private byte[] Build(out TrueTypePhantomPoints[] attachmentPhantoms)
    {
        attachmentPhantoms = null;
        if (!tables["CFF2"].Empty) return BuildCff2();
        if (tables["glyf"].Empty) throw new NotSupportedException("Unknown variable outline format.");
        var replacement = new Dictionary<uint, byte[]>();
        byte[] Copy(string tag)
        {
            byte[] bytes = tables[tag].Bytes.ToArray();
            replacement[OpenTypeTables.Tag(tag)] = bytes;
            return bytes;
        }
        var head = Copy("head");
        var hhea = Copy("hhea");
        int count = tables["maxp"].U16(4);
        bool longLoca = tables["head"].I16(50) == 1;
        var loca = tables["loca"];
        var source = tables["glyf"];
        byte[] offsets = new byte[(count + 1) * 4], hmtx = new byte[count * 4];
        bool vertical = !tables["vmtx"].Empty;
        byte[] vmtx = vertical ? new byte[count * 4] : null;
        var phantoms = new TrueTypePhantomPoints[count];
        using var glyf = new MemoryStream();
        int Offset(int id) => longLoca ? loca.U32(id * 4) : 2 * loca.U16(id * 2);
        for (int id = 0; id < count; id++)
        {
            U32(offsets, id * 4, checked((uint)glyf.Position));
            int start = Offset(id), size = Offset(id + 1) - start;
            var glyph = new FontTable(source.Bytes.Slice(start, size));
            var horizontal = Metric(id, false);
            var v = vertical ? Metric(id, true) : default;
            phantoms[id] = WriteGlyph(id, glyph, glyf, ref horizontal, ref v);
            WriteMetric(hmtx, id, horizontal);
            if (vertical) WriteMetric(vmtx, id, v);
            if ((glyf.Position & 1) != 0) glyf.WriteByte(0);
        }
        U32(offsets, count * 4, checked((uint)glyf.Position));
        I16(head, 50, 1); U32(head, 8, 0);
        U16(hhea, 34, count);
        replacement[OpenTypeTables.Tag("hmtx")] = hmtx;
        replacement[OpenTypeTables.Tag("glyf")] = glyf.ToArray();
        replacement[OpenTypeTables.Tag("loca")] = offsets;
        if (vertical)
        {
            U16(Copy("vhea"), 34, count);
            replacement[OpenTypeTables.Tag("vmtx")] = vmtx;
        }
        UpdateBounds(replacement[OpenTypeTables.Tag("glyf")], offsets, head, hmtx, vmtx, phantoms);
        if (hasPointAttachments) attachmentPhantoms = phantoms;
        return Pack(replacement, 0x10000);
    }

    private byte[] BuildCff2()
    {
        int count = tables["maxp"].U16(4);
        var replacement = new Dictionary<uint, byte[]>();
        replacement[OpenTypeTables.Tag("CFF ")] = new Cff2Instance(tables["CFF2"], coordinates).Build(count);
        var head = tables["head"].Bytes.ToArray();
        U32(head, 8, 0);
        replacement[OpenTypeTables.Tag("head")] = head;
        foreach (bool vertical in new[] {false, true})
        {
            string header = vertical ? "vhea" : "hhea", metrics = vertical ? "vmtx" : "hmtx";
            var variation = tables[vertical ? "VVAR" : "HVAR"];
            if (tables[header].Empty || variation.Empty) continue;
            byte[] h = tables[header].Bytes.ToArray(), m = new byte[4 * count];
            U16(h, 34, count);
            for (int i = 0; i < count; i++)
            {
                var metric = Metric(i, vertical);
                WriteMetric(m, i, (metric.Advance + Round(MetricDelta(variation, 8, i) ?? 0),
                    metric.Bearing + Round(MetricDelta(variation, 12, i) ?? 0)));
            }
            replacement[OpenTypeTables.Tag(header)] = h;
            replacement[OpenTypeTables.Tag(metrics)] = m;
        }
        ApplyCff2VerticalOrigins(replacement, count);
        return Pack(replacement, OpenTypeTables.Tag("OTTO"));
    }

    private byte[] Pack(Dictionary<uint, byte[]> replacement, uint signature)
    {
        ApplyGlobalMetrics(replacement);
        var color = tables["COLR"];
        if (color.Length >= 34 && color.U16(0) == 1 && color.U32(30) != 0 && coordinates.Any(x => x != 0))
            replacement[OpenTypeTables.Tag("COLR")] = InstancePaints(color);
        var excluded = InstanceOnly.Select(OpenTypeTables.Tag).ToHashSet();
        excluded.Add(OpenTypeTables.Tag("CFF2"));
        var records = tables.Records.Where(p => !excluded.Contains(p.Key)).ToDictionary();
        foreach (var (tag, bytes) in replacement) records[tag] = new FontTable(bytes);
        return PackTables(records, signature);
    }

    internal static byte[] PackTables(Dictionary<uint, FontTable> records, uint signature)
    {
        var sorted = records.OrderBy(p => p.Key).ToArray();
        int length = checked(12 + sorted.Length * 16 + sorted.Sum(p => (p.Value.Length + 3) & ~3));
        var result = new byte[length];
        U32(result, 0, signature); U16(result, 4, sorted.Length);
        int power = BitOperations.Log2((uint)sorted.Length);
        U16(result, 6, 16 << power); U16(result, 8, power); U16(result, 10, 16 * sorted.Length - (16 << power));
        int cursor = 12 + 16 * sorted.Length, headOffset = 0;
        for (int i = 0; i < sorted.Length; i++)
        {
            var (tag, original) = sorted[i];
            ReadOnlySpan<byte> bytes = original.Bytes.Span;
            bytes.CopyTo(result.AsSpan(cursor));
            if (tag == OpenTypeTables.Tag("head"))
            {
                headOffset = cursor;
                U32(result, cursor + 8, 0);
            }
            int padded = (bytes.Length + 3) & ~3;
            int entry = 12 + 16 * i;
            U32(result, entry, tag); U32(result, entry + 4, Checksum(result.AsSpan(cursor, padded)));
            U32(result, entry + 8, (uint)cursor); U32(result, entry + 12, (uint)bytes.Length);
            cursor += padded;
        }
        U32(result, headOffset + 8, unchecked(0xb1b0afbau - Checksum(result)));
        return result;
    }
    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (int i = 0; i < data.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[i..]));
        return sum;
    }
    private (int Advance, int Bearing) Metric(int id, bool vertical) => (tables.Advance(id, vertical), tables.Bearing(id, vertical));
    private static void WriteMetric(byte[] bytes, int id, (int Advance, int Bearing) metric)
    {
        U16(bytes, id * 4, Math.Clamp(metric.Advance, 0, 65535));
        I16(bytes, id * 4 + 2, Math.Clamp(metric.Bearing, short.MinValue, short.MaxValue));
    }
}
