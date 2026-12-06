using System.Globalization;
using System.IO.Compression;
using WindEngine;

internal static class OpenTypeFixtureTests
{
    public static void CharacterMaps()
    {
        using var file = FontFixture.Open("Adobe-OpenType-tests.zip");
        using var archive = new ZipArchive(file);
        int count = 0;
        foreach (var suite in archive.Entries.Where(e => e.FullName.StartsWith("tests/cmap", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(suite.Open());
            while (reader.ReadLine() is { } line)
            {
                if (!line.StartsWith("../", StringComparison.Ordinal)) continue;
                var fields = line.Split(';');
                var tables = ReadFont(archive, fields[0][3..]);
                var cmap = new OpenTypeCmap(tables["cmap"]);
                int[] codes = Scalars(fields[2]);
                string actual = "[" + string.Join('|', codes.Select(cmap.Glyph)) + "]";
                if (actual != fields[3]) throw new Exception($"{suite.Name} {fields[2]} expected {fields[3]}, got {actual}.");
                count++;
            }
        }
        if (count != 11) throw new Exception("Incomplete Adobe cmap tests.");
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
