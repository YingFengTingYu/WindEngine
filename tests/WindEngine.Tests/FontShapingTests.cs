using WindEngine;

internal static class FontShapingTests
{
    public static void Family()
    {
        var family = FontStyleDefinition.Parse("""{"family":[{"resource":"Regular"},{"resource":"Medium","weight":500},{"resource":"Bold","weight":700},{"resource":"Italic","italic":true},{"resource":"Narrow","width":75}]}""");
        if (family.SelectFace(new(450)).Font != "Medium" || family.SelectFace(new(700)).Font != "Bold" ||
            family.SelectFace(new(400, 90)).Font != "Narrow" || family.SelectFace(new(400, 100, true)).Font != "Italic" ||
            family.GetResourceIds().Count() != 5 || family.Font != null) throw new Exception("Font family resolution.");
    }

    public static void Shape()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new StbFontData(app.Render);
        var resources = new EngineResources(app.Resources);
        using var arabicAsset = resources.NotoSansArabic.Load();
        using var hebrewAsset = resources.NotoSansHebrew.Load();
        using var devaAsset = resources.NotoSansDevanagari.Load();
        var arabic = data.LoadResidentFace(arabicAsset.Value.Bytes);
        var hebrew = data.LoadResidentFace(hebrewAsset.Value.Bytes);
        var deva = data.LoadResidentFace(devaAsset.Value.Bytes);
        var run = data.GetRun(new[] { arabic, hebrew, deva }, 48, 0, false);
        var joined = run.Shape("بب", 0, true);
        int[] ids = joined.Glyphs.Select(g => data.GetMetrics(g.GlyphIndex).GlyphId).ToArray();
        if (!ids.SequenceEqual(new[] { arabic.FindGlyph(0xfe90), arabic.FindGlyph(0xfe91) }))
            throw new Exception("Arabic contextual forms or visual order are incorrect: " + string.Join(',', ids));
        if (run.Shape("لا", 0, true).Count != 1) throw new Exception("Lam-alef ligature.");
        var vowel = run.Shape("कि", 0, true);
        if (vowel.Count != 2 || data.GetMetrics(vowel.Glyphs[^1].GlyphIndex).GlyphId != deva.FindGlyph('क') ||
            vowel.Cells.Length != 1 || vowel.Cells[0].End != 2) throw new Exception("Devanagari pre-base matra and caret cluster.");
        var marked = run.Shape("שָ", 0, true);
        if (marked.Count != 2 || marked.Cells.Length != 1 || marked.Glyphs[0].X == marked.Glyphs[1].X)
            throw new Exception("Hebrew combining mark placement.");
        var map = new TextHitMap(run.Shape("אב 12", 0, true).Cells);
        if (map.HitTest(float.PositiveInfinity) != 0 || map.Move(0, -1) != 1 || map.CaretX(0) <= map.CaretX(1))
            throw new Exception("RTL hit testing and caret movement.");
        if (run.Shape("क्ष", 0, true).Count >= 3) throw new Exception("Devanagari conjunct.");
    }
}
