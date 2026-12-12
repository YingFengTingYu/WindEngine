using WindEngine.Resources;
using System.Globalization;
using System.IO.Compression;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Text.Unicode;

internal static class FontCoverageTests
{
    public static void DefaultFaces()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        var resources = new EngineResources(app.Resources);
        using var cjk = resources.NotoSansCjk.Load();
        using var emoji = resources.NotoColorEmoji.Load();
        using var unifont = resources.Unifont.Load();
        using var upper = resources.UnifontUpper.Load();
        using var data = new FontCache(app.Render);
        var han = data.Sources.LoadResidentFace(cjk.Value.Bytes, 2);
        var color = data.Sources.LoadResidentFace(emoji.Value.Bytes);
        var basic = data.Sources.LoadResidentFace(unifont.Value.Bytes);
        var supplemental = data.Sources.LoadResidentFace(upper.Value.Bytes);

        using var report = new StreamReader(FontFixture.Open("unicode-18-missing-glyphs.txt"));
        var expectedMissing = new HashSet<int>();
        bool ranges = false;
        while (report.ReadLine() is { } line)
        {
            if (line.StartsWith("所有默认缺字区间", StringComparison.Ordinal)) ranges = true;
            if (!ranges || !line.StartsWith("U+", StringComparison.Ordinal)) continue;
            var (first, last) = Range(line[..line.IndexOf(' ')].Replace("U+", ""));
            for (int c = first; c <= last; c++) expectedMissing.Add(c);
        }

        using var fixture = FontFixture.Open("DerivedGeneralCategory-18.txt.gz");
        using var gzip = new GZipStream(fixture, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        int tested = 0, missing = 0;
        while (reader.ReadLine() is { } row)
        {
            var fields = row.Split('#')[0].Split(';', StringSplitOptions.TrimEntries);
            if (fields.Length < 2 || fields[1] != "Zs" && !"LMNPS".Contains(fields[1][0])) continue;
            var (first, last) = Range(fields[0]);
            for (int c = first; c <= last; c++)
            {
                if (UnicodeTextData.DefaultIgnorable(c)) continue;
                tested++;
                bool covered = han.FindGlyph(c) != 0 || basic.FindGlyph(c) != 0 || supplemental.FindGlyph(c) != 0 ||
                    UnicodeTextData.EmojiPresentation(c) && color.FindGlyph(c) != 0;
                if (!covered) missing++;
                if (covered == expectedMissing.Contains(c) || !covered && color.FindGlyph(c) != 0)
                    throw new Exception($"Bundled coverage changed at U+{c:X}. Check the raw font maps and update the coverage report.");
            }
        }
        if (tested != 172369 || missing != 85689 || expectedMissing.Count != missing)
            throw new Exception($"Bundled coverage checked {tested} scalars, found {missing} missing, report lists {expectedMissing.Count}.");
    }

    private static (int First, int Last) Range(string text)
    {
        var parts = text.Split("..");
        return (int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(parts[^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }
}
