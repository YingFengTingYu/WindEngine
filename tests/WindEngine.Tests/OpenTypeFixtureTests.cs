using System.Globalization;
using System.IO.Compression;
using WindEngine;

internal static class OpenTypeFixtureTests
{
    public static void CharacterMaps() => Check(name => name.StartsWith("cmap", StringComparison.Ordinal), 11);
    public static void PairPositioning() => Check(name => name.StartsWith("gpos2_", StringComparison.Ordinal), 13);
    public static void LigatureMarks() => Check(name => name == "gpos5.tests", 2);

    private static readonly FontFeatureSettings Features = FontFeatureSettings.Create(null, new Dictionary<string, bool> { ["test"] = true });

    private static void Check(Func<string, bool> select, int expected)
    {
        using var file = FontFixture.Open("Adobe-OpenType-tests.zip");
        using var archive = new ZipArchive(file);
        int count = 0;
        foreach (var suite in archive.Entries.Where(e => e.FullName.StartsWith("tests/", StringComparison.Ordinal) && select(e.Name)))
        {
            using var reader = new StreamReader(suite.Open());
            while (reader.ReadLine() is { } line)
            {
                if (!line.StartsWith("../", StringComparison.Ordinal)) continue;
                var fields = line.Split(';');
                var tables = ReadFont(archive, fields[0][3..]);
                string actual = Shape(tables, Scalars(fields[2]), fields[1]);
                if (actual != fields[3]) throw new Exception($"{suite.Name} {fields[2]} expected {fields[3]}, got {actual}.");
                count++;
            }
        }
        if (count != expected) throw new Exception($"Expected {expected} Adobe OpenType cases, ran {count}.");
    }

    private static string Shape(OpenTypeTables tables, int[] scalars, string options)
    {
        bool positions = options.EndsWith("--ned", StringComparison.Ordinal);
        if (!options.StartsWith("--features=\"test\" --single-par --no-clusters --no-glyph-names ", StringComparison.Ordinal) ||
            !positions && !options.Contains("--no-positions", StringComparison.Ordinal))
            throw new Exception($"Unsupported fixture options {options}");
        var cmap = new OpenTypeCmap(tables["cmap"]);
        var glyphs = scalars.Select((code, i) => new ShapedGlyph(cmap.Glyph(code), code, i, i + 1)).ToList();
        new OpenTypeShaper(tables, "DFLT", null, false, glyphs, Features).Apply("test");
        var gdef = tables["GDEF"];
        var classes = gdef.Empty ? default : gdef.Offset(4);
        foreach (var glyph in glyphs) glyph.Advance = classes.Class(glyph.Id) == 3 ? 0 : tables.Advance(glyph.Id);
        new OpenTypeShaper(tables, "DFLT", null, true, glyphs, Features).Apply("test");

        float pen = 0;
        var origins = new Dictionary<ShapedGlyph, float>();
        foreach (var glyph in glyphs)
        {
            origins.Add(glyph, pen);
            pen += glyph.Advance;
        }
        var result = new List<string>();
        foreach (var glyph in glyphs)
        {
            var root = glyph;
            float x = glyph.X, y = glyph.Y;
            while (root.AttachedTo != null)
            {
                root = root.AttachedTo;
                x += root.X;
                y += root.Y;
            }
            x += origins[root];
            string id = glyph.Id.ToString(CultureInfo.InvariantCulture);
            result.Add(positions && (x != 0 || y != 0) ? FormattableString.Invariant($"{id}@{x},{y}") : id);
        }
        return "[" + string.Join('|', result) + "]";
    }

    private static OpenTypeTables ReadFont(ZipArchive fixture, string name)
    {
        using var input = fixture.GetEntry(name).Open();
        using var output = new MemoryStream();
        input.CopyTo(output);
        byte[] bytes = output.ToArray();
        return new(bytes, StbFontFace.ValidateFont(bytes, 0));
    }

    private static int[] Scalars(string input) => input.Split(',').Select(token =>
        int.Parse(token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
}
