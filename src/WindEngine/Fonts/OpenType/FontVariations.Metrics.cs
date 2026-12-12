using System.Text;

namespace WindEngine.Fonts.OpenType;

internal sealed partial class FontVariations
{
    private void ApplyCff2VerticalOrigins(Dictionary<uint, byte[]> replacement, int glyphCount)
    {
        var origins = tables["VORG"];
        var variation = tables["VVAR"];
        const int verticalOriginMapping = 20;
        if (origins.Length < 8 || variation.Length < verticalOriginMapping + 4 ||
            variation.Tag(verticalOriginMapping) == 0) return;

        int defaultOrigin = origins.I16(4);
        var records = new List<(int Glyph, int Origin)>();
        for (int glyph = 0; glyph < glyphCount; glyph++)
        {
            int baseOrigin = tables.VerticalOrigin(glyph) ?? defaultOrigin;
            int delta = Round(MetricDelta(variation, verticalOriginMapping, glyph) ?? 0);
            int origin = (int)Math.Clamp((long)baseOrigin + delta, short.MinValue, short.MaxValue);
            if (origin != defaultOrigin) records.Add((glyph, origin));
        }

        var instance = new byte[8 + records.Count * 4];
        U32(instance, 0, origins.Tag(0));
        I16(instance, 4, defaultOrigin);
        U16(instance, 6, records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            U16(instance, 8 + 4 * i, records[i].Glyph);
            I16(instance, 10 + 4 * i, records[i].Origin);
        }
        replacement[OpenTypeTables.Tag("VORG")] = instance;
    }

    private void ApplyGlobalMetrics(Dictionary<uint, byte[]> replacement)
    {
        var mvar = tables["MVAR"];
        if (mvar.Empty || mvar.U16(0) != 1 || mvar.U16(8) == 0) return;
        int stride = mvar.U16(6);
        if (stride < 8) throw new InvalidDataException("Invalid MVAR record size.");
        var store = mvar.Offset(10);
        var os2 = tables["OS/2"];
        var hhea = tables["hhea"];
        bool synchronized = os2.Length >= 74 && hhea.Length >= 10 &&
            os2.Bytes.Span.Slice(68, 6).SequenceEqual(hhea.Bytes.Span.Slice(4, 6));
        for (int i = 0; i < mvar.U16(8); i++)
        {
            int at = 12 + i * stride;
            string tag = Encoding.ASCII.GetString(mvar.Bytes.Span.Slice(at, 4));
            (string table, int offset) = tag switch
            {
                "hasc" => ("OS/2", 68), "hdsc" => ("OS/2", 70), "hlgp" => ("OS/2", 72),
                "hcla" => ("OS/2", 74), "hcld" => ("OS/2", 76),
                "vasc" => ("vhea", 4), "vdsc" => ("vhea", 6), "vlgp" => ("vhea", 8),
                "hcrs" => ("hhea", 18), "hcrn" => ("hhea", 20), "hcof" => ("hhea", 22),
                "vcrs" => ("vhea", 18), "vcrn" => ("vhea", 20), "vcof" => ("vhea", 22),
                "xhgt" => ("OS/2", 86), "cpht" => ("OS/2", 88),
                "sbxs" => ("OS/2", 10), "sbys" => ("OS/2", 12), "sbxo" => ("OS/2", 14), "sbyo" => ("OS/2", 16),
                "spxs" => ("OS/2", 18), "spys" => ("OS/2", 20), "spxo" => ("OS/2", 22), "spyo" => ("OS/2", 24),
                "strs" => ("OS/2", 26), "stro" => ("OS/2", 28), "undo" => ("post", 8), "unds" => ("post", 10),
                ['g', 's', 'p', >= '0' and <= '9'] => ("gasp", 4 + 4 * (tag[3] - '0')),
                _ => (null, 0)
            };
            if (table == null || tables[table].Length < offset + 2) continue;
            int delta = (int)MathF.Floor(ItemDelta(store, mvar.U16(at + 4), mvar.U16(at + 6)) + .5f);
            if (delta == 0) continue;
            OffsetMetric(table, offset, delta, tag is "hcla" or "hcld" || table == "gasp");
            if (synchronized && table == "OS/2" && offset is >= 68 and <= 72)
                OffsetMetric("hhea", offset - 64, delta, false);
        }

        void OffsetMetric(string name, int offset, int delta, bool unsigned)
        {
            uint tag = OpenTypeTables.Tag(name);
            if (!replacement.TryGetValue(tag, out var bytes))
                replacement[tag] = bytes = tables[name].Bytes.ToArray();
            var data = new FontTable(bytes);
            if (unsigned) U16(bytes, offset, (int)Math.Clamp((long)data.U16(offset) + delta, 0, ushort.MaxValue));
            else I16(bytes, offset, (int)Math.Clamp((long)data.I16(offset) + delta, short.MinValue, short.MaxValue));
        }
    }
}
