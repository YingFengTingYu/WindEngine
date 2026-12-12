using WindEngine.Assets.Storage;
using WindEngine.Graphics.Drawing;
using System.Buffers.Binary;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Fonts.OpenType;
using WindEngine.Resources;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;

internal static class FontShapingTests
{
    public static void Family()
    {
        var family = FontStyleDefinition.Parse("""{"family":[{"resource":"Regular"},{"resource":"Medium","weight":500},{"resource":"Bold","weight":700},{"resource":"Italic","italic":true},{"resource":"Narrow","width":75}]}""");
        if (family.SelectFace(new(450)).Font != "Medium" || family.SelectFace(new(700)).Font != "Bold" ||
            family.SelectFace(new(400, 90)).Font != "Narrow" || family.SelectFace(new(400, 100, true)).Font != "Italic" ||
            family.GetResourceIds().Count() != 5 || family.Font != null) throw new Exception("Font family resolution.");
    }

    public static void Vertical()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        var run = data.GetRun(new[] { face }, 64, 0, false);
        var right = run.Columns.Vertical("甲（A\n乙", 200, 0, 5, VerticalColumnOrder.RightToLeft, TextTrimming.None, true);
        var left = run.Columns.Vertical("甲（A\n乙", 200, 0, 5, VerticalColumnOrder.LeftToRight, TextTrimming.None, true);
        if (right.Columns != 2 || right.Glyphs[0].X <= right.Glyphs[^1].X || left.Glyphs[0].X >= left.Glyphs[^1].X ||
            right.Glyphs[0].Clockwise || !right.Glyphs[2].Clockwise || right.Glyphs[1].Clockwise ||
            right.Glyphs[1].Entry.Metrics.GlyphId == face.FindGlyph('（'))
            throw new Exception("CJK vertical forms, sideways Latin, or column progression.");
        using var font = app.Fonts.Create(32);
        foreach (string word in new[] { "AV", "To", "ffi", "office", "甲AV", "AV\tTo" })
        {
            var natural = run.Columns.Vertical(word, float.PositiveInfinity, 0, 4, VerticalColumnOrder.RightToLeft, TextTrimming.None, true);
            var fitting = run.Columns.Vertical(word, natural.Height + .001f, 0, 4, VerticalColumnOrder.RightToLeft, TextTrimming.None, true);
            var narrow = run.Columns.Vertical(word, natural.Height - .01f, 0, 4, VerticalColumnOrder.RightToLeft, TextTrimming.None, true);
            if (natural.Columns != 1 || fitting.Columns != 1 || narrow.Columns <= 1 || !natural.Glyphs.SequenceEqual(fitting.Glyphs))
                throw new Exception($"Vertical wrapping and drawing disagree for {word}.");
        }
        var order = VerticalColumnOrder.LeftToRight;
        var avEllipsis = run.Columns.Vertical("AV…", float.PositiveInfinity, 0, 1, order, TextTrimming.None, true);
        var trimmed = run.Columns.Vertical("AV甲乙丙丁", avEllipsis.Height + .001f, 0, 1, order, TextTrimming.Ellipsis, true);
        if (trimmed.Lines[0].End != 2 || !trimmed.Glyphs.SequenceEqual(avEllipsis.Glyphs) || trimmed.Height != avEllipsis.Height)
            throw new Exception("Vertical ellipsis must match the painted form of the retained kerned pair and suffix.");
        var clipped = new string('甲', 80) + "\U00018e00";
        font.MeasureVerticalText(clipped, 64, 1, trimming: TextTrimming.Ellipsis);
        if (app.Fonts.LoadedDefaultFontCount != 1) throw new Exception("Truncated vertical text loaded a font for its hidden tail.");
        foreach (string tail in new[] { "\U00018e00", "👩‍💻" }) VerticalFallbacks(font, tail);
        font.AdvanceReduction = 3;
        if (Math.Abs(font.MeasureVerticalText("AVATAR").Y - font.MeasureTextWidth("AVATAR")) > .01f)
            throw new Exception("Sideways vertical text must retain the shaped tracking.");
        font.AdvanceReduction = 0;
        var size = font.MeasureVerticalText("東京、ABC。", 72);
        using var surface = driver.CreateRenderTarget(180, 120);
        var g = surface.GetGraphics(app.Render);
        g.Clear(Color.Transparent);
        font.DrawVerticalString(g, "東京、ABC。", 4, 4, Color.White, 72);
        if (size.X <= font.GetHeight() || size.Y > 72 || !driver.ReadArgb(surface).Any(p => p != 0)) throw new Exception("Vertical measurement and rasterization.");
        foreach (var direction in new[] { VerticalColumnOrder.LeftToRight, VerticalColumnOrder.RightToLeft })
        {
            font.ScaleX = font.ScaleY = 1;
            font.AdvanceReduction = 0;
            var retained = font.LayoutVerticalText("甲\nAV", 110, order: direction);
            var band = retained.Selection(2, 3).Single();
            var pos = retained.GetCaretPosition(new(2));
            if (Math.Abs(pos.X - band.X) > .001 || Math.Abs(pos.Y - band.Y) > .001 ||
                retained.HitTestCaret((float)(band.X + band.Width / 2), (float)band.Y + .1f).Offset != 2)
                throw new Exception("Vertical selection and caret must share original offsets in either column order.");
            g.SetColor(Color.White);
            g.Clear(Color.Transparent);
            g.DrawText(retained, 4, 4);
            int[] before = driver.ReadArgb(surface);
            font.ScaleX = font.ScaleY = 1.5f;
            font.AdvanceReduction = 2;
            g.Clear(Color.Transparent);
            g.DrawText(retained, 4, 4);
            if (!before.Any(p => p != 0) || !driver.ReadArgb(surface).SequenceEqual(before))
                throw new Exception("Drawing a retained vertical layout must reuse its original glyph positions.");
        }
        g.PrepareForReuse();
        VerticalCarets(app);
        VerticalLayers(data, face);
    }

    public static void UprightContext()
    {
        // The font maps 五 and 六 directly to the contextual vertical alternate and
        // ligature. Their outlines, vertical advances and bearings are the reference.
        const string context = "\u4e00\u4e8c", expectedContext = "\u4e94\u4e8c";
        const string ligature = "\u4e09\u56db", expectedLigature = "\u516d";
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(FontFixture.Mount(app.Resources, "upright-context", "UprightContextFixture.ttf"), 40);
        using var surface = driver.CreateRenderTarget(160, 100);
        var g = surface.GetGraphics(app.Render);
        g.SetColor(Color.White);
        try
        {
            var contextual = font.LayoutVerticalText(context);
            var directlyMapped = font.LayoutVerticalText(expectedContext);
            int[] pixels = Draw(contextual);
            if (contextual.Height != 52 || font.MeasureVerticalText(context).Y != 52 ||
                contextual.GetCaretPosition(new(1)).Y != 20 || contextual.Selection(1, 2).Single() is not { Y: 20, Height: 32 } ||
                Math.Abs(contextual.Layers[0].Glyphs[0].Y - 25.6f) > .001f ||
                !contextual.Layers[0].Glyphs.SequenceEqual(directlyMapped.Layers[0].Glyphs) ||
                !pixels.Any(pixel => pixel != 0) || !pixels.SequenceEqual(Draw(directlyMapped)))
                throw new Exception($"The upright contextual alternate had height {contextual.Height} or differed from its directly mapped reference.");

            var untransformed = font.LayoutVerticalText(context, [new("vert", 0, 0, 1)]);
            if (untransformed.Height != 60 || pixels.SequenceEqual(Draw(untransformed)))
                throw new Exception("The scoped vert value did not prevent the contextual alternate.");
            var fitting = font.LayoutVerticalText(context, 52);
            var wrapped = font.LayoutVerticalText(context, 32);
            var hardBreak = font.LayoutVerticalText("\u4e00\n\u4e8c");
            if (fitting.Layers[0].Columns != 1 || !fitting.Layers[0].Glyphs.SequenceEqual(contextual.Layers[0].Glyphs) ||
                wrapped.Layers[0].Lines[0].End != 1 || wrapped.Height != 32 ||
                !Draw(wrapped).SequenceEqual(Draw(hardBreak)))
                throw new Exception("Column boundaries must remove the cross-grapheme context before drawing.");

            var mixed = font.LayoutVerticalText("A" + context);
            var masked = font.LayoutVerticalText("A" + context, [new("vert", 0, 1, 1)]);
            if (!mixed.Layers[0].Glyphs[0].Clockwise || mixed.Height + 8 != masked.Height ||
                mixed.Layers[0].Glyphs[1].Entry != contextual.Layers[0].Glyphs[0].Entry)
                throw new Exception("Upright contextual shaping lost its source feature range after a sideways run.");

            var punctuation = font.LayoutVerticalText("\u3008" + context + "\u3002");
            if (!punctuation.Layers[0].Glyphs[0].Clockwise || punctuation.Layers[0].Glyphs[^1].Clockwise ||
                punctuation.Layers[0].Glyphs[1].Entry != contextual.Layers[0].Glyphs[0].Entry)
                throw new Exception("Tr fallback and Tu orientation must survive adjacent upright shaping.");

            var contracted = font.LayoutVerticalText(ligature, 20);
            var single = font.LayoutVerticalText(expectedLigature);
            var inner = contracted.GetCaretPosition(new(1));
            if (contracted.Layers[0].Columns != 1 || contracted.Height != 20 ||
                contracted.Layers[0].Glyphs.Single() is not { Source: 0, SourceEnd: 2, Clockwise: false } ||
                inner.Y != 10 || contracted.HitTestCaret(inner.X, inner.Y).Offset != 1 ||
                contracted.Selection(0, 1).Single() is not { Y: 0, Height: 10 } ||
                contracted.Selection(1, 2).Single() is not { Y: 10, Height: 10 } ||
                !Draw(contracted).SequenceEqual(Draw(single)))
                throw new Exception("An upright ligature must use its vertical metrics while preserving both source caret cells.");
            var separated = font.LayoutVerticalText(ligature, [new("liga", 0, 1, 1)]);
            if (separated.Height != 56 || separated.Layers[0].Glyphs.Length != 2)
                throw new Exception("A scoped liga value must disable an upright ligature across its source graphemes.");
        }
        finally { g.PrepareForReuse(); }

        int[] Draw(VerticalTextLayout layout)
        {
            g.Clear(Color.Transparent);
            g.DrawText(layout, 8, 8);
            return driver.ReadArgb(surface);
        }
    }

    public static void UprightPositioning()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("UprightPositioningFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "UprightPositioning" }, data, _ => face);
        using var surface = driver.CreateRenderTarget(232, 250);
        var g = surface.GetGraphics(app.Render);
        g.SetColor(Color.White);
        try
        {
            const string pair = "\u4e00\u4e8c", contextual = "\u4e09\u56db\u4e94";
            var positioned = font.LayoutVerticalText(pair);
            // Baseline coordinates and advances in the generated fixture's HarfBuzz TTB oracle.
            Check(positioned, 155, [(1, 0, 23, 31), (2, 1, 13, 124)]);
            float y = positioned.GetCaretPosition(new(1)).Y;
            if (font.MeasureVerticalText(pair).Y != positioned.Height || y != 80 ||
                positioned.HitTestCaret(50, y).Offset != 1 ||
                positioned.Selection(1, 2).Single() is not { Y: 80, Height: 75 })
                throw new Exception("Upright pair positioning must share geometry across measurement, caret and selection.");

            int[] positionedPixels = Draw(positioned);
            g.Clear(Color.Transparent);
            g.DrawText(font.LayoutVerticalText("\u4e00"), 15, 16);
            g.DrawText(font.LayoutVerticalText("\u4e8c"), 10, 103);
            if (!positionedPixels.Any(pixel => pixel != 0) || !positionedPixels.SequenceEqual(driver.ReadArgb(surface)))
                throw new Exception("Upright pair pixels differ from individually placed reference glyphs.");
            g.Clear(Color.Transparent);
            font.DrawVerticalString(g, pair, 12, 20, Color.White);
            if (!positionedPixels.SequenceEqual(driver.ReadArgb(surface)))
                throw new Exception("Direct vertical drawing must paint the same positioned glyphs as retained drawing.");

            var masked = font.LayoutVerticalText(pair, [new("vkrn", 0, 1, 1)]);
            Check(masked, 150, [(1, 0, 20, 35), (2, 1, 15, 111)]);
            var wrapped = font.LayoutVerticalText(pair, 150);
            if (wrapped.Layers[0].Columns != 2 || wrapped.Height != 80 ||
                !Draw(wrapped).SequenceEqual(Draw(font.LayoutVerticalText("\u4e00\n\u4e8c"))))
                throw new Exception("A column break must remove pair placement and advances across the break.");
            var mixed = font.LayoutVerticalText("A" + pair, [new("vkrn", 0, 2, 1)]);
            if (!mixed.Layers[0].Glyphs[0].Clockwise ||
                Math.Abs(mixed.Layers[0].Glyphs[2].Y - mixed.GetCaretPosition(new(1)).Y - 111) > .001f)
                throw new Exception("The upright vkrn range must stay on the original source after a sideways run.");

            Check(font.LayoutVerticalText("\u4e8c\u4e09"), 222.5f, [(2, 0, 15, 41), (3, 1, 25, 131.5f)]);
            var contracted = font.LayoutVerticalText(contextual, 57.001f);
            Check(contracted, 57, [(3, 0, 32, 28), (4, 1, 20, 48), (5, 2, 25, 89.5f)]);
            if (contracted.Layers[0].Columns != 1 || font.MeasureVerticalText(contextual, 57.001f).Y != contracted.Height ||
                contracted.GetCaretPosition(new(1)).Y != 5 || contracted.GetCaretPosition(new(2)).Y != 30)
                throw new Exception("Column fitting must probe past an overflowing prefix with pending upright GPOS context.");
            Check(font.LayoutVerticalText(contextual[..2]), 155, [(3, 0, 25, 39), (4, 1, 20, 173)]);

            var marked = font.LayoutVerticalText("\u4e00\u3005\u303b\u4e8c");
            Check(marked, 150, [(1, 0, 20, 35), (6, 1, 40, 8.5f), (7, 2, 47, -8), (2, 3, 15, 111)]);
            if (marked.Selection(1, 3).Any(r => r.Height > .001f) || marked.GetCaretPosition(new(3)).Y != 70)
                throw new Exception("Cross-grapheme mark attachments must stay on the parent without adding advance.");

            var style = FontStyleDefinition.Parse("""
                {"font":"UprightPositioning","layers":[{"name":"body","size":100},{"name":"decoration","size":50}],"layout_layer":"body"}
                """);
            using var layered = new TrueTypeFont(100, 0, style, data, _ => face);
            var decoration = layered.LayoutVerticalText("\u4e00\u3005\u303b\u4e8c").Layers[1].Glyphs;
            if (Math.Abs(decoration[1].Y - 21.75f) > .001f || Math.Abs(decoration[2].Y - 13.5f) > .001f)
                throw new Exception("Decorative layers must align an upright mark with its base's body cell.");

            using var smaller = new TrueTypeFont(50, 0, new FontStyleDefinition { Font = "UprightPositioning" }, data, _ => face);
            if (Math.Abs(smaller.MeasureVerticalText("\u4e94").Y - 12.5f) > .001f)
                throw new Exception("A vertical device delta must apply only at the requested ppem.");
        }
        finally { g.PrepareForReuse(); }

        int[] Draw(VerticalTextLayout layout)
        {
            g.Clear(Color.Transparent);
            g.DrawText(layout, 12, 20);
            return driver.ReadArgb(surface);
        }

        void Check(VerticalTextLayout layout, float height, (int Id, int Source, float X, float Y)[] expected)
        {
            var glyphs = layout.Layers[0].Glyphs;
            if (Math.Abs(layout.Height - height) > .001f || glyphs.Length != expected.Length)
                throw new Exception($"Expected upright height {height} with {expected.Length} glyphs, got {layout.Height} with {glyphs.Length} glyphs.");
            for (int i = 0; i < glyphs.Length; i++)
            {
                var (id, cluster, x, positionY) = expected[i];
                var glyph = glyphs[i];
                if (glyph.Entry.Metrics.GlyphId != id || glyph.Source != cluster || glyph.Clockwise ||
                    Math.Abs(glyph.X - x) > .001f || Math.Abs(glyph.Y - positionY) > .001f)
                    throw new Exception($"Expected glyph {id} at ({x}, {positionY}) for {cluster}, got {glyph}.");
            }
        }
    }

    public static void VariationSelectorSource()
    {
        using var input = FontFixture.Open("HorizontalCursiveFixture.ttf");
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        var tables = new OpenTypeTables(buffer.ToArray(), 0).Records.ToDictionary();
        // Synthetic cmap: the compatibility ideograph F900 and its canonical
        // counterpart 8C48 have distinct outlines. Only F900 has UVS records.
        // FE00 and E0100 select glyph 3, FE01 selects glyph 2, and FE02 is unregistered.
        tables[OpenTypeTables.Tag("cmap")] = new(Convert.FromBase64String(
            "AAAAAgAAAAUAAAAUAAMACgAAAFoADgAAAEYAAAADAP4AAAAAAAAAACsA/gEAAAAAAAAANA4BAAAAAAAAAAA9AAAAAQD5AAADAAAAAQD5AAACAAAAAQD5AAADAAwAAAAAADQAAAAAAAAAAwAATgAAAE4AAAAAAwAAjEgAAIxIAAAAAgAA+QAAAPkAAAAAAQ=="));
        var imported = FontVariations.PackTables(tables, 0x00010000);
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadFace(imported);
        var run = data.GetRun([face], 100 * FontCache.Resolution, 0, false);
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "VariationSelectorSource" }, data, _ => face);
        foreach (var (text, id, width, height) in new[]
        {
            ("\uf900\ufe00", 3, 50, 90), ("\uf900\ufe01", 2, 70, 85),
            ("\uf900\ufe01\ufe00", 2, 70, 85), ("\uf900\U000e0100", 3, 50, 90),
            ("\uf900\ufe02", 1, 60, 140), ("\uf900", 2, 70, 85)
        })
        {
            var layout = font.LayoutText(text);
            var upright = font.LayoutVerticalText(text);
            var glyph = run.Shape(text, 0, false).Glyphs.Single();
            if (glyph.Entry.Metrics.GlyphId != id ||
                upright.Layers[0].Glyphs.Single().Entry.Metrics.GlyphId != id ||
                layout.Width != width || font.MeasureTextWidth(text) != width ||
                upright.Height != height || font.MeasureVerticalText(text).Y != height)
                throw new Exception($"Variation sequence U+{string.Join(" U+", text.EnumerateRunes().Select(r => $"{r.Value:X}"))} must select glyph {id}.");
            var caret = layout.GetCaretPosition(new(text.Length));
            var uprightCaret = upright.GetCaretPosition(new(text.Length));
            if (caret.X != width || layout.HitTestCaret(caret.X, caret.Y).Offset != text.Length ||
                layout.Selection(0, text.Length).Single().Width != width ||
                uprightCaret.Y != height || upright.HitTestCaret(uprightCaret.X, uprightCaret.Y).Offset != text.Length ||
                upright.Selection(0, text.Length).Single().Height != height)
                throw new Exception("The variation sequence must occupy one editing cell in both directions.");
        }

        using var surface = driver.CreateRenderTarget(135, 215);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        try
        {
            canvas.Clear(Color.Transparent);
            canvas.DrawText(font.LayoutText("\uf900\ufe00"), 8, 0);
            canvas.DrawText(font.LayoutVerticalText("\uf900\ufe00"), 8, 100);
            var variant = driver.ReadArgb(surface);
            canvas.Clear(Color.Transparent);
            canvas.DrawText(font.LayoutText("一"), 8, 0);
            canvas.DrawText(font.LayoutVerticalText("一"), 8, 100);
            if (!variant.Any(pixel => pixel != 0) || !driver.ReadArgb(surface).SequenceEqual(variant))
                throw new Exception("Both renderers must paint the specified variation outline.");
        }
        finally { canvas.PrepareForReuse(); }
    }

    public static void VariationSelectorFallback()
    {
        using var input = FontFixture.Open("HorizontalCursiveFixture.ttf");
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        var tables = new OpenTypeTables(buffer.ToArray(), 0).Records.ToDictionary();
        var primaryMap = Convert.FromBase64String(
            "AAAAAQADAAoAAAAMAAwAAAAAADQAAAAAAAAAAwAAgqYAAIKmAAAAAQAAgqcAAIKnAAAAAQAAgqgAAIKoAAAAAQ==");
        // The U+82A6 pair follows the format 14 example. The first selector
        // uses a non-default glyph, including two bases absent from the fallback's nominal map.
        // The second selector has a default range from U+82A6 through U+82A7.
        var mappedMap = Convert.FromBase64String(
            "AAAAAgAAAAUAAAAUAAMACgAAAE8ADgAAADsAAAACDgEAAAAAAAAAACAOAQEAAAAzAAAAAAAAAAMAgqYAAwCCqAADAIKpAAMAAAABAIKmAQAMAAAAAABAAAAAAAAAAAQAAE4AAABOAAAAAAMAAE4BAABOAQAAAAIAAIKmAACCpgAAAAIAAIKnAACCpwAAAAI=");
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        var primary = Load(primaryMap);
        var mapped = Load(mappedMap);
        var style = new FontStyleDefinition { Font = "Primary", Fallback = ["Mapped"] };
        using var font = new TrueTypeFont(100, 0, style, data, name => name == "Primary" ? primary : mapped);
        var run = data.GetRun([primary, mapped], 100 * FontCache.Resolution, 0, false);
        foreach (var (text, face, id, width, height) in new[]
        {
            ("\u82a6", primary, 1, 60, 140),
            ("\u82a6\U000e0100", mapped, 3, 50, 90),
            ("\u82a6\U000e0101", mapped, 2, 70, 85),
            ("\u82a7\U000e0101", mapped, 2, 70, 85),
            ("\u82a8\U000e0100", mapped, 3, 50, 90),
            ("\u82a9\U000e0100", mapped, 3, 50, 90),
            ("\u82a8\U000e0101", primary, 1, 60, 140),
            ("\u82a6\U000e01ef", primary, 1, 60, 140)
        })
        {
            var layout = font.LayoutText(text);
            var upright = font.LayoutVerticalText(text);
            var normal = run.Shape(text, 0, false).Glyphs.Single().Entry.Metrics;
            var vertical = upright.Layers[0].Glyphs.Single().Entry.Metrics;
            if (normal.Face != face || vertical.Face != face || normal.GlyphId != id || vertical.GlyphId != id ||
                layout.Width != width || font.MeasureTextWidth(text) != width ||
                upright.Height != height || font.MeasureVerticalText(text).Y != height)
                throw new Exception($"Variation fallback lost glyph {id} or its advances for {text}.");
            var caret = layout.GetCaretPosition(new(text.Length));
            var uprightCaret = upright.GetCaretPosition(new(text.Length));
            if (caret.X != width || uprightCaret.Y != height ||
                layout.HitTestCaret(caret.X, caret.Y).Offset != text.Length ||
                upright.HitTestCaret(uprightCaret.X, uprightCaret.Y).Offset != text.Length ||
                layout.Selection(0, text.Length).Single().Width != width ||
                upright.Selection(0, text.Length).Single().Height != height)
                throw new Exception("A fallback variation sequence must remain one editing cell on either axis.");
        }

        var brokenMap = (byte[])mappedMap.Clone();
        // A format 14 data offset that points past its subtable into the nominal map.
        brokenMap[40] = 0x40;
        var broken = Load(brokenMap);
        var brokenRun = data.GetRun([primary, broken], 100 * FontCache.Resolution, 0, false);
        var brokenGlyph = brokenRun.Shape("\u82a6\U000e0100", 0, false).Glyphs.Single().Entry.Metrics;
        if (brokenGlyph.Face != primary || brokenGlyph.GlyphId != 1)
            throw new Exception("A malformed variation record must leave nominal fallback usable.");

        var slots = new List<int>();
        var probes = new List<int>();
        var fallbacks = new FontFallbackChain(slot =>
        {
            slots.Add(slot);
            return slot == 0 ? mapped : primary;
        }, slot =>
        {
            probes.Add(slot);
            return slot == 0 ? mapped : primary;
        }, hasVerticalMeasurement: true);
        using var lazy = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Primary" }, data, _ => primary);
        lazy.ReplaceFallbackFaces(fallbacks);
        if (lazy.LayoutText("\u82a6\U000e0100").Width != 50 || lazy.MeasureTextWidth("\u82a6\U000e01ef") != 60 ||
            !slots.SequenceEqual([0]) || !probes.Contains(0) || probes.Contains(FontFallbackChain.UpperSlot))
            throw new Exception("Probe the coverage of variation fallbacks and load outlines only for the selected BMP face.");

        using var surface = driver.CreateRenderTarget(125, 235);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        try
        {
            canvas.Clear(Color.Transparent);
            canvas.DrawText(font.LayoutText("\u82a6\U000e0100"), 8, 0);
            canvas.DrawText(font.LayoutVerticalText("\u82a6\U000e0100"), 8, 110);
            var variant = driver.ReadArgb(surface);
            canvas.Clear(Color.Transparent);
            canvas.DrawText(font.LayoutText("一"), 8, 0);
            canvas.DrawText(font.LayoutVerticalText("一"), 8, 110);
            if (!variant.Any(pixel => pixel != 0) || !driver.ReadArgb(surface).SequenceEqual(variant))
                throw new Exception("A variant selected from fallback must paint the reference outline on both axes.");
        }
        finally { canvas.PrepareForReuse(); }

        FontFace Load(byte[] map)
        {
            tables[OpenTypeTables.Tag("cmap")] = new(map);
            return data.Sources.LoadFace(FontVariations.PackTables(tables, 0x00010000));
        }
    }

    public static void HorizontalCursive()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("HorizontalCursiveFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        var run = data.GetRun([face], 100 * FontCache.Resolution, 0, false);
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "HorizontalCursive" }, data, _ => face);
        using var surface = driver.CreateRenderTarget(245, 245);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        const string ltr = "一二三", rtl = "بتث";
        try
        {
            // HarfBuzz 15 positions at 1000 units per em, scaled to 100 px.
            Check(ltr, [], [(1, 3, -5), (2, 15, 27), (3, 18, 58)], [0, 1, 2, 3], [0, 25, 31, 68]);
            Check(ltr, Back(3), [(1, 3, -68), (2, 15, -35), (3, 18, -2)], [0, 1, 2, 3], [0, 25, 31, 68]);
            Check(rtl, [], [(3, 0, 58), (2, 46, 27), (1, 60, -5)], [0, 1, 2, 3], [117, 108, 58, 0]);
            Check(rtl, Back(3), [(3, 0, -2), (2, 46, -35), (1, 60, -68)], [0, 1, 2, 3], [117, 108, 58, 0]);
            Check("一二́三", [], [(1, 3, -5), (2, 15, 27), (4, 31, -6), (3, 18, 58)], [0, 1, 3, 4], [0, 25, 31, 68]);
            Check("بتَث", Back(4), [(3, 0, -2), (4, 62, -67), (2, 46, -35), (1, 60, -68)], [0, 1, 3, 4], [117, 108, 58, 0]);
            Check("بتَث", [new("ss01", 1, 0, 4)], [(3, 0, -2), (4, 62, -67), (2, 46, -35), (1, 60, -68)],
                [0, 1, 3, 4], [117, 108, 58, 0]);
            Check(ltr, [new("curs", 0, 1, 1)], [(1, 3, -5), (2, 68, -6), (3, 130, -2)], [0, 1, 2, 3], [0, 60, 130, 180]);
            Check(rtl, [new("curs", 0, 1, 1)], [(3, 0, -2), (2, 58, -6), (1, 123, -5)], [0, 1, 2, 3], [180, 120, 50, 0]);

            var fitted = font.LayoutText(ltr, [], width: 68);
            if (fitted.Lines.Count != 1 || Math.Abs(fitted.Width - 68) > .001f || font.MeasureTextWidth(ltr[..2]) != 77)
                throw new Exception("The complete cursive chain must fit after its last join shortens the prefix.");
            var wrapped = font.LayoutText(ltr, [], width: 60);
            if (wrapped.Lines.Count != 3 || wrapped.Lines[0].Length != 1 || wrapped.Lines[1].Length != 1)
                throw new Exception("Horizontal text must reshape the chain on each side of a line break.");

            CheckPixels(ltr, fitted, ("一", 3, -5), ("二", 15, 27), ("三", 18, 58));
            CheckPixels(rtl, font.LayoutText(rtl), ("ث", 0, 58), ("ت", 46, 27), ("ب", 60, -5));
        }
        finally { canvas.PrepareForReuse(); }

        static TextFeatureRange[] Back(int length) => [new("curs", 0, 0, length), new("ss01", 1, 0, length)];

        void Check(string text, TextFeatureRange[] features, (int Id, int X, int Y)[] expected, int[] offsets, int[] stops)
        {
            var shape = run.Shape(text, 0, false, ranges: TextFeatureSlice.Create(features, text.Length));
            var layout = font.LayoutText(text, features);
            int width = Math.Max(stops[0], stops[^1]);
            if (shape.Glyphs.Length != expected.Length || Math.Abs(shape.Width - width) > .001f || Math.Abs(layout.Width - width) > .001f ||
                Math.Abs(font.MeasureTextWidth(text, features) - width) > .001f)
                throw new Exception($"Expected horizontal cursive width {width} for {text}, got {layout.Width}.");
            for (int i = 0; i < shape.Glyphs.Length; i++)
            {
                var glyph = shape.Glyphs[i];
                var (id, x, y) = expected[i];
                if (glyph.Entry.Metrics.GlyphId != id || Math.Abs(glyph.X - x) > .001f || Math.Abs(glyph.Y - y) > .001f)
                    throw new Exception($"Expected cursive glyph {id} at ({x},{y}) for {text}, got {glyph}.");
            }
            for (int i = 0; i < stops.Length; i++)
            {
                var caret = layout.GetCaretPosition(new(offsets[i]));
                if (Math.Abs(caret.X - stops[i]) > .001f || layout.HitTestCaret(caret.X, caret.Y).Offset != offsets[i])
                    throw new Exception($"Cursive caret for {text} at {offsets[i]} must hit {stops[i]}, got {caret}.");
                if (i + 1 < stops.Length &&
                    Math.Abs(layout.Selection(offsets[i], offsets[i + 1]).Sum(rect => rect.Width) - Math.Abs(stops[i + 1] - stops[i])) > .001f)
                    throw new Exception($"Cursive selection for {text} must use the same adjusted advances.");
            }
        }

        void CheckPixels(string text, TextLayout layout, params (string Text, int X, int Y)[] reference)
        {
            const int x = 22, top = 75;
            canvas.Clear(Color.Transparent);
            canvas.DrawText(layout, x, top);
            var retained = driver.ReadArgb(surface);
            canvas.Clear(Color.Transparent);
            foreach (var (single, dx, dy) in reference)
                canvas.DrawText(font.LayoutText(single, [new("dist", 0, 0, 1), new("kern", 0, 0, 1)]), x + dx, top + dy);
            if (!retained.Any(pixel => pixel != 0) || !driver.ReadArgb(surface).SequenceEqual(retained))
                throw new Exception($"Cursive glyph pixels for {text} must match the separately painted reference.");
            canvas.Clear(Color.Transparent);
            canvas.SetFont(font);
            canvas.DrawString(text, x, top + (int)layout.Lines[0].Baseline);
            if (!driver.ReadArgb(surface).SequenceEqual(retained))
                throw new Exception($"Immediate and retained cursive glyph pixels differ for {text}.");
        }
    }

    public static void UprightCursive()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var source = FontFixture.Open("UprightCursiveFixture.ttf");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "UprightCursive" }, data, _ => face);
        using var surface = driver.CreateRenderTarget(240, 210);
        var g = surface.GetGraphics(app.Render);
        g.SetColor(Color.White);
        try
        {
            const string chain = "一二三", marked = "一二々三";
            var forward = font.LayoutVerticalText(chain, 147);
            // Positions from the fixture's HarfBuzz TTB oracle, scaled and centered in the column.
            Check(forward, 147, [(24, 31), (36, 63), (39, 96)], [0, 36, 73, 147]);
            if (font.MeasureVerticalText(chain, 147).Y != 147)
                throw new Exception("Cursive column fitting must use the same advances as retained layout.");
            CheckPixels(forward, (chain[..1], 0, 0), (chain[1..2], 13, 27), (chain[2..], 14, 57));

            var backward = font.LayoutVerticalText(chain, [new("curs", 0, 0, 3), new("ss01", 1, 0, 3)]);
            Check(backward, 147, [(11, 31), (22, 63), (25, 96)], [0, 36, 73, 147]);
            CheckPixels(backward, (chain[..1], -13, 0), (chain[1..2], -1, 27), (chain[2..], 0, 57));

            var withMark = font.LayoutVerticalText(marked);
            Check(withMark, 147, [(24, 31), (36, 63), (51, 29), (39, 96)], [0, 36, 73, 73, 147]);
            CheckPixels(withMark, (chain[..1], 0, 0), (chain[1..2], 13, 27), ("々", 1, 12), (chain[2..], 14, 57));

            var disabled = font.LayoutVerticalText(chain, [new("curs", 0, 1, 1)]);
            Check(disabled, 325, [(24, 31), (23, 176), (25, 274)], [0, 140, 235, 325]);
            foreach (var order in new[] { VerticalColumnOrder.LeftToRight, VerticalColumnOrder.RightToLeft })
            {
                var wrapped = font.LayoutVerticalText(chain, 122, order: order);
                var hardBreak = font.LayoutVerticalText("一二\n三", order: order);
                var beforeBreak = wrapped.GetCaretPosition(new(2, TextAffinity.Upstream));
                var afterBreak = wrapped.GetCaretPosition(new(2));
                if (wrapped.Height != 122 || wrapped.Layers[0].Columns != 2 ||
                    beforeBreak == afterBreak || beforeBreak.Y != 122 || afterBreak.Y != 0 ||
                    wrapped.HitTestCaret(beforeBreak.X, beforeBreak.Y) != new TextCaret(2, TextAffinity.Upstream) ||
                    !Draw(wrapped).SequenceEqual(Draw(hardBreak)))
                    throw new Exception("A fitted column must retain the first join and reshape at its break.");
            }

            var mixed = font.LayoutVerticalText("AB" + chain);
            double sideways = font.MeasureTextWidth("AB");
            if (mixed.Layers[0].Glyphs.Take(2).Any(glyph => !glyph.Clockwise) ||
                Math.Abs(mixed.GetCaretPosition(new(2)).Y - sideways) > .001f ||
                Math.Abs(mixed.Height - sideways - 147) > .001f)
                throw new Exception("Cursive positioning must keep sideways text on its horizontal advances.");
        }
        finally { g.PrepareForReuse(); }

        void Check(VerticalTextLayout layout, float height, (float X, float Y)[] positions, float[] carets)
        {
            var glyphs = layout.Layers[0].Glyphs;
            if (Math.Abs(layout.Height - height) > .001f || glyphs.Length != positions.Length ||
                layout.Layers[0].Columns != 1)
                throw new Exception($"Expected one cursive column of height {height}, got {layout.Layers[0].Columns} with height {layout.Height}.");
            for (int i = 0; i < glyphs.Length; i++)
            {
                var glyph = glyphs[i];
                var (x, y) = positions[i];
                if (glyph.Source != i || glyph.Clockwise || Math.Abs(glyph.X - x) > .001f || Math.Abs(glyph.Y - y) > .001f)
                    throw new Exception($"Expected upright cursive glyph {i} at ({x}, {y}), got {glyph}.");
            }
            for (int i = 0; i < carets.Length; i++)
            {
                var caret = layout.GetCaretPosition(new(i));
                bool distinctStop = (i == 0 || carets[i] > carets[i - 1]) && (i == carets.Length - 1 || carets[i] < carets[i + 1]);
                if (Math.Abs(caret.Y - carets[i]) > .001f ||
                    distinctStop && layout.HitTestCaret(caret.X, caret.Y).Offset != i)
                    throw new Exception($"Cursive caret {i} must share the adjusted advance at {carets[i]}.");
                if (i + 1 == carets.Length) continue;
                double selected = layout.Selection(i, i + 1).Sum(rect => rect.Height);
                if (Math.Abs(selected - (carets[i + 1] - carets[i])) > .001f)
                    throw new Exception($"Cursive selection {i} must use the adjusted cell.");
            }
        }

        int[] Draw(VerticalTextLayout layout)
        {
            g.Clear(Color.Transparent);
            g.DrawText(layout, 20, 30);
            return driver.ReadArgb(surface);
        }

        void CheckPixels(VerticalTextLayout layout, params (string Text, int X, int Y)[] reference)
        {
            var actual = Draw(layout);
            g.Clear(Color.Transparent);
            foreach (var (text, x, y) in reference)
                g.DrawText(font.LayoutVerticalText(text), 20 + x, 30 + y);
            if (!actual.Any(pixel => pixel != 0) || !actual.SequenceEqual(driver.ReadArgb(surface)))
                throw new Exception("Cursive pixels must match the glyphs placed individually at the reference positions.");
        }
    }

    public static void UprightBitmapCursive()
    {
        using var source = FontFixture.Open("UprightCursiveFixture.ttf");
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        var tables = new OpenTypeTables(buffer.ToArray(), 0).Records.ToDictionary();
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var surface = driver.CreateRenderTarget(180, 210);
        var canvas = surface.GetGraphics(app.Render);
        const string chain = "一二三", marked = "一二々三";
        try
        {
            canvas.SetColor(Color.White);
            foreach (var (color, format) in new[] { (false, 6), (true, 6), (true, 18) })
            {
                var (locations, images) = CursiveStrike(color, format);
                tables[OpenTypeTables.Tag(color ? "CBLC" : "EBLC")] = new(locations);
                tables[OpenTypeTables.Tag(color ? "CBDT" : "EBDT")] = new(images);
                var face = data.Sources.LoadFace(FontVariations.PackTables(tables, 0x00010000));
                using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "CursiveBitmap", Smoothing = false }, data, _ => face);
                var forward = font.LayoutVerticalText(chain, 141);
                CheckGeometry(forward, [0, 18, 55, 141]);
                if (font.MeasureVerticalText(chain, 141).Y != forward.Height)
                    throw new Exception("Cursive bitmap column fitting and retained layout must use the same advances.");
                CheckPixels(forward, color, (-11, 6), (5, 30), (5, 75));
                var withMark = font.LayoutVerticalText(marked);
                CheckGeometry(withMark, [0, 18, 55, 55, 141]);
                // The mark lookup precedes vkrn's one-pixel X shift to the chain.
                CheckPixels(withMark, color, (-11, 6), (5, 30), (15, 7), (5, 75));
                var reversed = font.LayoutVerticalText(chain, [new("curs", 0, 0, 3), new("ss01", 1, 0, 3)]);
                CheckGeometry(reversed, [0, 18, 55, 141]);
                CheckPixels(reversed, color, (-13, 6), (2, 30), (2, 75));
                tables.Remove(OpenTypeTables.Tag(color ? "CBLC" : "EBLC"));
                tables.Remove(OpenTypeTables.Tag(color ? "CBDT" : "EBDT"));
            }
        }
        finally { canvas.PrepareForReuse(); }

        static void CheckGeometry(VerticalTextLayout layout, int[] stops)
        {
            if (layout.Layers[0].Columns != 1 || Math.Abs(layout.Height - stops[^1]) > .001f)
                throw new Exception($"Expected a single bitmap column of height {stops[^1]}, got {layout.Layers[0].Columns} columns at {layout.Height}.");
            for (int i = 0; i < stops.Length; i++)
            {
                var caret = layout.GetCaretPosition(new(i));
                if (Math.Abs(caret.Y - stops[i]) > .001f ||
                    (i == 0 || stops[i] != stops[i - 1]) && (i == stops.Length - 1 || stops[i] != stops[i + 1]) &&
                    layout.HitTestCaret(caret.X, caret.Y).Offset != i)
                    throw new Exception($"Bitmap caret {i} must be at {stops[i]}, got {caret}.");
                if (i + 1 < stops.Length && Math.Abs(layout.Selection(i, i + 1).Sum(rect => rect.Height) - (stops[i + 1] - stops[i])) > .001f)
                    throw new Exception($"Bitmap selection {i} must use the joined caret positions.");
            }
        }

        void CheckPixels(VerticalTextLayout layout, bool color, params (int X, int Y)[] positions)
        {
            canvas.Clear(Color.Transparent);
            canvas.DrawText(layout, 20, 12);
            var expected = new int[driver.ReadArgb(surface).Length];
            int center = 20 + (int)(layout.Width / 2);
            foreach (var (x, y) in positions)
                expected[checked((12 + y) * surface.Width + center + x)] = color ? unchecked((int)0xff4080c0) : -1;
            if (!driver.ReadArgb(surface).SequenceEqual(expected))
            {
                var actual = driver.ReadArgb(surface).Select((pixel, i) => (pixel, i)).Where(p => p.pixel != 0)
                    .Select(p => $"{p.i % surface.Width - center},{p.i / surface.Width - 12}:{(uint)p.pixel:x8}");
                throw new Exception($"Bitmap pixels must meet at the design anchors. Got {string.Join(" ", actual)}. " +
                    $"Width {layout.Width}, glyphs {string.Join(" ", layout.Layers[0].Glyphs.Select(g => $"({g.X:R},{g.Y:R})"))}.");
            }
        }
    }

    private static (byte[] Locations, byte[] Images) CursiveStrike(bool color, int format)
    {
        // Both image formats use distinct horizontal and vertical bearings. In the 100 ppem
        // strike the vertical origins, relative to the design origin, are (18,17),
        // (20,29), (2,12) and (4,16). The outlines deliberately have other origins.
        byte[][] metrics =
        [
            [1, 1, 3, 7, 60, unchecked((byte)-15), 10, 100],
            [1, 1, 7, 15, 70, unchecked((byte)-13), 14, 80],
            [1, 1, 4, 3, 50, 2, 9, 75],
            [1, 1, 2, 4, 20, unchecked((byte)-2), 12, 30],
        ];
        var png = format == 18
            ? Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNwaDjwHwAFBAKAPJ4DgAAAAABJRU5ErkJggg==")
            : [];
        int version = color ? 0x00030000 : 0x00020000;
        int recordSize = format == 18 ? 12 + png.Length : color ? 12 : 9;
        byte[] locations = new byte[92], images = new byte[4 + recordSize * metrics.Length];
        BinaryPrimitives.WriteInt32BigEndian(locations, version);
        BinaryPrimitives.WriteInt32BigEndian(images, version);
        BinaryPrimitives.WriteInt32BigEndian(locations.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32BigEndian(locations.AsSpan(8), 56);
        BinaryPrimitives.WriteInt32BigEndian(locations.AsSpan(12), locations.Length - 56);
        BinaryPrimitives.WriteInt32BigEndian(locations.AsSpan(16), 1);
        locations[48 + 1] = locations[56 + 1] = 1;
        locations[50 + 1] = locations[58 + 1] = (byte)metrics.Length;
        locations[52] = locations[53] = 100;
        locations[54] = color ? (byte)32 : (byte)1;
        locations[55] = 3;
        locations[63] = 8;
        locations[65] = 1;
        locations[67] = (byte)format;
        locations[71] = 4;
        ReadOnlySpan<byte> bgra = [0xc0, 0x80, 0x40, 0xff];
        for (int i = 0; i <= metrics.Length; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(locations.AsSpan(72 + 4 * i), i * recordSize);
            if (i == metrics.Length) break;
            int position = 4 + recordSize * i;
            metrics[i].CopyTo(images.AsSpan(position));
            if (format == 18)
            {
                BinaryPrimitives.WriteInt32BigEndian(images.AsSpan(position + 8), png.Length);
                png.CopyTo(images.AsSpan(position + 12));
            }
            else if (color) bgra.CopyTo(images.AsSpan(position + 8));
            else images[position + 8] = 0x80;
        }
        return (locations, images);
    }

    public static void LigatureCarets()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        var resource = FontFixture.Mount(app.Resources, "upright-carets", "UprightCaretFixture.ttf");
        using var font = app.Fonts.Create(resource, 40);

        // HarfBuzz supplies the positioned glyph origin and fontTools resolves the GDEF coordinates.
        var design = font.LayoutVerticalText("一二三", 44);
        Check(design, 0, 0, 8, 30, 44);
        if (design.HitTestCaret(design.GetCaretPosition(new(0)).X, 6).Offset != 1)
            throw new Exception("An upright ligature hit must use the non-uniform first cell.");
        Check(font.LayoutVerticalText("一二三", [new("dist", 0, 0, 3)]), 0, 0, 10, 32, 44);
        Check(font.LayoutVerticalText("四五"), 0, 0, 15, 44);
        CheckHorizontal(font.LayoutText("四五"), 10);
        Check(font.LayoutVerticalText("六七"), 0, 0, 11, 44);
        using var larger = app.Fonts.Create(resource, 48);
        Check(larger.LayoutVerticalText("六七"), 0, 0, 10.8f, 52.8f);

        foreach (var sample in new[] { "丁戊", "己庚", "辛壬" })
            Check(font.LayoutVerticalText(sample), 0, 0, 22, 44);
        CheckHorizontal(font.LayoutText("辛壬"), 12);
        foreach (var sample in new[] { "八九十", "甲乙丙" })
            Check(font.LayoutVerticalText(sample), 0, 0, 44f / 3, 88f / 3, 44);

        Check(font.LayoutVerticalText("A一二三"), 1, 24, 32, 54, 68);
        Check(font.LayoutVerticalText("A一二三", [new("liga", 0, 2, 1)]), 1, 24, 64, 104, 144);
        Check(font.LayoutVerticalText("ab"), 0, 0, 14, 24);
        Near(font.LayoutText("ab").GetCaretPosition(new(1)).X, 14);

        font.ScaleY = 1.5f;
        Check(font.LayoutVerticalText("一二三"), 0, 0, 12, 45, 66);
        font.ScaleY = 1;
        font.AdvanceReduction = 6;
        Check(font.LayoutVerticalText("一二三"), 0, 0, 26f / 3, 52f / 3, 26);

        var variable = FontFixture.Mount(app.Resources, "upright-variable-carets", "UprightCaretVariableFixture.ttf");
        using var normal = app.Fonts.Create(variable, new FontFaceRequest(400), 40);
        using var heavy = app.Fonts.Create(variable, new FontFaceRequest(800), 40);
        Check(normal.LayoutVerticalText("六七"), 0, 0, 9, 44);
        Check(heavy.LayoutVerticalText("六七"), 0, 0, 1, 44);

        var cffResource = FontFixture.Mount(app.Resources, "cff-carets", "CffCaretFixture.otf");
        var cff2Resource = FontFixture.Mount(app.Resources, "cff2-carets", "Cff2CaretFixture.otf");
        using var cff = app.Fonts.Create(cffResource, 40);
        using var cff2 = app.Fonts.Create(cff2Resource, new FontFaceRequest(400), 40);
        using var cff2Heavy = app.Fonts.Create(cff2Resource, new FontFaceRequest(800), 40);
        foreach (var cubic in new[] { cff, cff2, cff2Heavy })
        {
            CheckHorizontal(cubic.LayoutText("一二"), 11);
            Check(cubic.LayoutVerticalText("一二"), 0, 0, 17, 44);
        }
        CheckHorizontal(cff.LayoutText("三四"), 19);
        Check(cff.LayoutVerticalText("三四"), 0, 0, 9, 44);
        CheckHorizontal(cff2.LayoutText("三四"), 17);
        Check(cff2.LayoutVerticalText("三四"), 0, 0, 11, 44);
        CheckHorizontal(cff2Heavy.LayoutText("三四"), 21);
        Check(cff2Heavy.LayoutVerticalText("三四"), 0, 0, 7, 44);

        static void CheckHorizontal(TextLayout layout, float split)
        {
            Near(layout.Width, 24);
            var caret = layout.GetCaretPosition(new(1));
            Near(caret.X, split);
            if (layout.HitTestCaret(split, caret.Y).Offset != 1)
                throw new Exception($"Expected a horizontal hit at UTF-16 offset 1, X {split}.");
            var first = layout.Selection(0, 1).Single();
            var second = layout.Selection(1, 2).Single();
            Near((float)first.X, 0);
            Near((float)first.Width, split);
            Near((float)second.X, split);
            Near((float)second.Width, 24 - split);
        }

        static void Check(VerticalTextLayout layout, int start, params float[] boundary)
        {
            Near(layout.Height, boundary[^1]);
            for (int i = 0; i < boundary.Length; i++)
            {
                var caret = layout.GetCaretPosition(new(start + i));
                Near(caret.Y, boundary[i]);
                if (layout.HitTestCaret(caret.X, boundary[i]).Offset != start + i)
                    throw new Exception($"Expected an upright hit at UTF-16 offset {start + i}, Y {boundary[i]}.");
                if (i == 0) continue;
                var selection = layout.Selection(start + i - 1, start + i).Single();
                Near((float)selection.Y, boundary[i - 1]);
                Near((float)selection.Height, boundary[i] - boundary[i - 1]);
            }
        }

        static void Near(float actual, float expected)
        {
            if (!(Math.Abs(actual - expected) <= .001f))
                throw new Exception($"Expected caret geometry {expected}, got {actual}.");
        }
    }

    public static void Cff2VariableVerticalOrigins()
    {
        using var input = FontFixture.Open("Cff2CaretFixture.otf");
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        var tables = new OpenTypeTables(buffer.ToArray(), 0).Records.ToDictionary();
        // FontTools generated a VORG with default 700 and a specific origin of
        // 540 for 二. VVAR maps 3 separate origin deltas and one advance delta.
        tables[OpenTypeTables.Tag("VORG")] = new(Convert.FromBase64String("AAEAAAK8AAEAAgIc"));
        byte[] referenceBytes = FontVariations.PackTables(tables, OpenTypeTables.Tag("OTTO"));
        tables[OpenTypeTables.Tag("VVAR")] = new(Convert.FromBase64String(
            "AAEAAAAAABgAAAA7AAAAAAAAAAAAAABEAAEAAAAMAAEAAAAWAAEAAQAAQABAAAAFAAAAAQAAAFB4sBQAAAAFAAAAAQAAAgAFAAIDBAA="));
        byte[] variableBytes = FontVariations.PackTables(tables, OpenTypeTables.Tag("OTTO"));
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var surface = driver.CreateRenderTarget(160, 485);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        const string text = "三二一四";
        // HarfBuzz vertical origins and advances at the default, middle and end.
        (int Weight, int[] Origins, int FirstAdvance)[] expected =
        [
            (400, [700, 540, 700, 700], 110),
            (600, [710, 500, 760, 700], 114),
            (800, [720, 460, 820, 700], 118),
        ];
        try
        {
            foreach (var (weight, origins, firstAdvance) in expected)
            {
                using var font = Open(variableBytes, weight);
                using var reference = Open(referenceBytes, weight);
                var layout = font.LayoutVerticalText(text, maxHeight: firstAdvance + 330);
                int[] stops = [0, firstAdvance, firstAdvance + 110, firstAdvance + 220, firstAdvance + 330];
                if (layout.Layers[0].Columns != 1 || Math.Abs(layout.Height - stops[^1]) > .001f ||
                    Math.Abs(font.MeasureVerticalText(text, stops[^1]).Y - stops[^1]) > .001f)
                    throw new Exception($"Variable CFF2 column size differs at weight {weight}.");

                for (int i = 0; i < text.Length; i++)
                {
                    var positioned = layout.Layers[0].Glyphs[i];
                    var caret = layout.GetCaretPosition(new(i));
                    var selection = layout.Selection(i, i + 1).Single();
                    if (Math.Abs(positioned.Y - stops[i] - origins[i] / 10f) > .001f ||
                        Math.Abs(caret.Y - stops[i]) > .001f || layout.HitTestCaret(caret.X, caret.Y).Offset != i ||
                        Math.Abs(selection.Height - (stops[i + 1] - stops[i])) > .001f)
                        throw new Exception($"Incorrect CFF2 vertical origin at weight {weight}, glyph {text[i]}, Y {positioned.Y}.");
                }

                canvas.Clear(Color.Transparent);
                canvas.DrawText(layout, 8, 8);
                var retained = driver.ReadArgb(surface);
                canvas.Clear(Color.Transparent);
                for (int i = 0; i < text.Length; i++)
                {
                    int referenceOrigin = text[i] == '二' ? 540 : 700;
                    var glyph = reference.LayoutVerticalText(text.Substring(i, 1));
                    canvas.DrawText(glyph, 8, 8 + stops[i] + (origins[i] - referenceOrigin) / 10);
                }
                if (!retained.Any(pixel => pixel != 0) || !driver.ReadArgb(surface).SequenceEqual(retained))
                    throw new Exception($"CFF2 variable vertical glyphs differ from the independently placed outlines at weight {weight}.");
            }
        }
        finally { canvas.PrepareForReuse(); }

        TrueTypeFont Open(byte[] bytes, int weight)
        {
            var instance = FontVariations.Instantiate(new FontAsset(bytes), new Dictionary<string, float> { ["wght"] = weight },
                out var location, out _, out bool cff2);
            var face = data.Sources.LoadFace(instance ?? bytes, location: location, cff2Outlines: instance != null && cff2);
            return new(100, 0, new FontStyleDefinition { Font = "Cff2Vorg" }, data, _ => face);
        }
    }

    public static void ContextualVerticalPunctuation()
    {
        const string text = "\u3008\u4e00\u4e8c";
        const string mapped = "\u4e09\u4e00\u4e8c";
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        var resource = FontFixture.Mount(app.Resources, "contextual-vertical", "ContextualVerticalFixture.ttf");
        using var font = app.Fonts.Create(resource, 40, culture: "zh");
        using var surface = driver.CreateRenderTarget(160, 120);
        var g = surface.GetGraphics(app.Render);
        g.SetColor(Color.White);
        try
        {
            // The reference maps 三 straight to the 250-unit alternate whose
            // horizontal advance is 500 and vertical origin is 400 + 100.
            var contextual = font.LayoutVerticalText(text, 30);
            Check(contextual, font.LayoutVerticalText(mapped), "Contextual Tr must select the upright outline");
            var glyph = contextual.Layers[0].Glyphs[0];
            var caret = contextual.GetCaretPosition(new(1));
            if (contextual.Height != 30 || font.MeasureVerticalText(text, 30).Y != 30 || glyph.Clockwise ||
                Math.Abs(glyph.X - (contextual.Width / 2 - 10)) > .001f || Math.Abs(glyph.Y - 20) > .001f ||
                caret.Y != 10 || contextual.HitTestCaret(caret.X, caret.Y).Offset != 1 ||
                contextual.Selection(0, 1).Single() is not { Y: 0, Height: 10 })
                throw new Exception($"Contextual Tr must use its vertical metrics and fit after the second lookahead glyph. Height {contextual.Height}, origin {glyph.X}, {glyph.Y}.");

            // L maps directly to the same raw outline with its 900-unit sideways advance.
            var wrapped = font.LayoutVerticalText(text, 29);
            Check(wrapped, font.LayoutVerticalText("L\n\u4e00\u4e8c"), "A column break removes vertical lookup context");
            if (wrapped.Layers[0].Lines[0].End != 1 || wrapped.Height != 36 || !wrapped.Layers[0].Glyphs[0].Clockwise)
                throw new Exception("The wrapped punctuation must use its full rotated advance.");
            Check(font.LayoutVerticalText(text, [new("vert", 0, 0, 1)]),
                font.LayoutVerticalText("L\u4e00\u4e8c"), "Disabling vert leaves the punctuation rotated");
            Check(font.LayoutVerticalText("A" + text), font.LayoutVerticalText("A" + mapped),
                "A preceding sideways run preserves contextual vertical shaping");
            Check(font.LayoutVerticalText("A" + text, [new("vert", 0, 1, 1)]),
                font.LayoutVerticalText("AL\u4e00\u4e8c"), "Scoped vert uses the original offset after sideways text");

            // B is a sideways reference for the closing bracket. It supplies
            // context for the opening glyph and forms a rotated run with Latin.
            var mixed = font.LayoutVerticalText("\u3008\u4e00\u3009A");
            Check(mixed, font.LayoutVerticalText("\u4e09\u4e00BA"), "Only the substituted bracket turns upright");
            if (mixed.Layers[0].Glyphs.Select(glyph => glyph.Clockwise).ToArray() is not [false, false, true, true])
                throw new Exception("Unsubstituted Tr must remain sideways alongside Latin.");

            Check(font.LayoutVerticalText("\u300a"), font.LayoutVerticalText("X"),
                "An ordinary locl substitution does not turn Tr upright");

            using var required = app.Fonts.Create(resource, 40, culture: "ja");
            Check(required.LayoutVerticalText(text, [new("vert", 0, 0, 1)]), font.LayoutVerticalText(mapped),
                "A language-system required vert substitution still counts as vertical");
            if (required.MeasureTextWidth(text) != required.MeasureTextWidth("L\u4e00\u4e8c"))
                throw new Exception("The required vertical feature must stay in the vertical shaping stage.");

            // This face has no glyph for the corner bracket. The default CJK
            // fallback provides a vertical form, including in a measured column.
            const string fallback = "\u300c";
            using var defaultFont = app.Fonts.Create(40, culture: "zh");
            var fallbackReference = defaultFont.LayoutVerticalText(fallback);
            var fallbackLayout = font.LayoutVerticalText(fallback, fallbackReference.Height);
            if (fallbackLayout.Height != fallbackReference.Height || fallbackLayout.Layers[0].Glyphs.Single().Clockwise ||
                !Draw(fallbackLayout, center: true).SequenceEqual(Draw(fallbackReference, center: true)))
                throw new Exception("The chosen fallback face must supply the Tr vertical alternate and advance.");
        }
        finally { g.PrepareForReuse(); }

        void Check(VerticalTextLayout actual, VerticalTextLayout expected, string message)
        {
            var pixels = Draw(actual);
            if (actual.Width != expected.Width || actual.Height != expected.Height ||
                !pixels.Any(pixel => pixel != 0) || !pixels.SequenceEqual(Draw(expected)))
                throw new Exception($"{message}. Heights {actual.Height} and {expected.Height}.");
        }

        int[] Draw(VerticalTextLayout layout, bool center = false)
        {
            g.Clear(Color.Transparent);
            g.DrawText(layout, center ? 40 - layout.Width / 2 : 8, 8);
            return driver.ReadArgb(surface);
        }
    }

    private static void VerticalFallbacks(TrueTypeFont reference, string tail)
    {
        string prefix = "甲" + tail;
        string text = prefix + "甲乙丙丁";
        var expected = reference.LayoutVerticalText(prefix + "…");
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(32);
        float shortHeight = font.LayoutVerticalText("甲…").Height;
        var clipped = font.LayoutVerticalText(text, shortHeight, 1, trimming: TextTrimming.Ellipsis);
        var column = clipped.Layers[0].Lines.Single();
        if (column.End != 1 || !column.Ellipsized || clipped.Height != shortHeight || app.Fonts.LoadedDefaultFontCount != 1)
            throw new Exception($"Probing the clipped grapheme {tail} must not load a full fallback.");

        var visible = font.LayoutVerticalText(text, expected.Height + .001f, 1, trimming: TextTrimming.Ellipsis);
        var caret = visible.GetCaretPosition(new(1));
        if (visible.Layers[0].Lines.Single().End != prefix.Length || visible.Height != expected.Height ||
            !visible.Selection(1, prefix.Length).SequenceEqual(expected.Selection(1, prefix.Length)) ||
            visible.HitTestCaret(caret.X, caret.Y).Offset != 1 || app.Fonts.LoadedDefaultFontCount <= 1)
            throw new Exception($"The visible fallback {tail} must keep its full font's vertical metrics.");
    }

    private static void VerticalLayers(FontCache data, FontFace face)
    {
        var style = FontStyleDefinition.Parse("""
            {"font":"Cjk","layers":[{"name":"body","size":16},{"name":"decoration","size":36}],"layout_layer":"body","line_spacing_offset":7}
            """);
        using var font = new TrueTypeFont(16, 0, style, data, _ => face);
        const string text = "\u7532\u4e59\u4e19\u4e01";

        foreach (var order in new[] { VerticalColumnOrder.LeftToRight, VerticalColumnOrder.RightToLeft })
        {
            var oneColumn = font.LayoutVerticalText(text, 64, order: order);
            CheckLayers(oneColumn, 1, 4);
            var body = oneColumn.Layers[0].Glyphs;
            var decoration = oneColumn.Layers[1].Glyphs;
            for (int i = 1; i < decoration.Length; i++)
                if (Math.Abs(decoration[i].X - decoration[0].X) > .001f ||
                    Math.Abs((decoration[i].Y - decoration[0].Y) - (body[i].Y - body[0].Y)) > .001f)
                    throw new Exception("Decorative glyphs must follow the body column and advances.");

            var wrapped = font.LayoutVerticalText(text + text, 64, order: order);
            CheckLayers(wrapped, 2, 8);
            var columns = wrapped.Layers[1].Glyphs;
            if ((columns[4].X > columns[0].X) != (order == VerticalColumnOrder.LeftToRight) ||
                Math.Abs((columns[4].X - columns[0].X) - (wrapped.Layers[0].Lines[1].Left - wrapped.Layers[0].Lines[0].Left)) > .001f ||
                Math.Abs(columns[4].Y - columns[0].Y) > .001f)
                throw new Exception("Decoration must follow the body's column order and spacing.");

            var ellipsis = font.LayoutVerticalText(text + text, 64, 1, order, TextTrimming.Ellipsis);
            CheckLayers(ellipsis, 1, 4);
            if (ellipsis.Layers[0].Lines[0].End != 3 || ellipsis.Selection(3, text.Length * 2).Any())
                throw new Exception("Vertical ellipsis must preserve only the visible source text.");
            CheckLayers(font.LayoutVerticalText(text, 0, 1, order, TextTrimming.Ellipsis), 1, 0);
        }

        var hyphen = font.LayoutVerticalText("se-");
        var wrappedHyphen = font.LayoutVerticalText("se\u00adcret", hyphen.Height + .001f, 1);
        CheckLayers(wrappedHyphen, 1, 3);
        if (wrappedHyphen.Layers[0].Lines[0].End != 3 ||
            !wrappedHyphen.Layers[0].Glyphs.SequenceEqual(hyphen.Layers[0].Glyphs) ||
            !wrappedHyphen.Layers[1].Glyphs.SequenceEqual(hyphen.Layers[1].Glyphs))
            throw new Exception("All vertical layers must draw the same discretionary hyphen as the body.");

        void CheckLayers(VerticalTextLayout layout, int columns, int glyphs)
        {
            var body = layout.Layers[0];
            var decoration = layout.Layers[1];
            if (body.Columns != columns || !decoration.Lines.SequenceEqual(body.Lines) ||
                body.Glyphs.Length != glyphs || decoration.Glyphs.Length != glyphs)
                throw new Exception("All vertical layers must use the body columns and display text.");
            for (int i = 0; i < glyphs; i++)
            {
                var primary = body.Glyphs[i].Entry.Metrics;
                var secondary = decoration.Glyphs[i].Entry.Metrics;
                if (primary.GlyphId != secondary.GlyphId || primary.Pixels >= secondary.Pixels)
                    throw new Exception("Vertical decoration must keep its own size for the body's displayed glyphs.");
            }
        }
    }

    private static void VerticalCarets(TestApp app)
    {
        using var font = app.Fonts.Create(24);
        foreach (var order in new[] { VerticalColumnOrder.LeftToRight, VerticalColumnOrder.RightToLeft })
        {
            foreach (int spacing in new[] { 0, 8 })
            {
                font.LineSpacingOffset = spacing;
                var hardBreak = font.LayoutVerticalText("\u7532\n\u4e59", order: order);
                CheckCaret(hardBreak, new(0));
                CheckCaret(hardBreak, new(2));

                float maxHeight = font.MeasureVerticalText("\u7532").Y;
                var softWrap = font.LayoutVerticalText("\u7532\u4e59\u4e19", maxHeight, order: order);
                var upstream = new TextCaret(1, TextAffinity.Upstream);
                var downstream = new TextCaret(1, TextAffinity.Downstream);
                if (softWrap.GetCaretPosition(upstream).X == softWrap.GetCaretPosition(downstream).X)
                    throw new Exception($"Expected a soft wrap in {order} with column spacing {spacing}.");
                CheckCaret(softWrap, upstream);
                CheckCaret(softWrap, downstream);

                void CheckCaret(VerticalTextLayout layout, TextCaret caret)
                {
                    var position = layout.GetCaretPosition(caret);
                    if (layout.HitTestCaret(position.X, position.Y) != caret)
                        throw new Exception($"Vertical caret {caret} at {position} did not round-trip in {order} with column spacing {spacing}.");
                }
            }
        }
    }

    public static void Emoji()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(36);
        if (app.Fonts.LoadedDefaultFontCount != 1) throw new Exception("Only the primary face should load on first use.");
        font.MeasureTextWidth("默认 \u2066ABC\u2069");
        if (app.Fonts.LoadedDefaultFontCount != 1) throw new Exception("CJK and Latin should share the primary face.");
        using var surface = driver.CreateRenderTarget(150, 70);
        var g = surface.GetGraphics(app.Render);
        g.SetFont(font);
        foreach (char control in "\u061c\u200e\u200f\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069")
        {
            var rune = new System.Text.Rune(control);
            if (font.CharWidth(control) != 0 || font.RuneAdvance(rune, new System.Text.Rune('A')) != 0 ||
                font.RuneAdvance(new System.Text.Rune('A'), rune) != font.RuneAdvance(new System.Text.Rune('A'), null))
                throw new Exception($"Direction control U+{(int)control:X4} contributed a glyph advance.");
            g.Clear(Color.Transparent);
            g.DrawString(control.ToString(), 5, 48);
            if (driver.ReadArgb(surface).Any(p => p != 0) || font.GetTextHitMap(control.ToString()).Cells.Count != 0 ||
                app.Fonts.LoadedDefaultFontCount != 1) throw new Exception($"Direction control U+{(int)control:X4} triggered glyph lookup.");
        }
        if (font.GetTextHitMap("\u202eAB\u202c").HitTest(0) != 3)
            throw new Exception("The invisible RTL override must still reverse the visible letters.");
        foreach (var sequence in new[] { "😀", "👩‍👩‍👧‍👦", "👩‍💻", "🇨🇳", "👍🏽", "1️⃣", "\U0001F321\uFE0F" })
        {
            g.Clear(Color.Transparent);
            g.SetColor(Color.White);
            g.DrawString(sequence, 5, 48);
            int colors = driver.ReadArgb(surface).Where(c => ((c >> 16) & 255) != ((c >> 8) & 255)).Distinct().Count();
            if (!driver.ReadArgb(surface).Any(c => c != 0) || (sequence != "👩‍👩‍👧‍👦" && colors < 2) || font.GetTextHitMap(sequence).Cells.Count != 1 ||
                Math.Abs(font.MeasureTextWidth(sequence) - font.MeasureTextWidth("😀")) > 1)
                throw new Exception($"Incomplete color sequence {sequence}, colors={colors}, width={font.MeasureTextWidth(sequence)}.");
        }
        if (app.Fonts.LoadedDefaultFontCount != 2) throw new Exception("Color emoji should load only the color fallback.");
        g.Clear(Color.Transparent);
        g.DrawString("🚀", 5, 48);
        int[] original = driver.ReadArgb(surface);
        g.Clear(Color.Transparent);
        g.SetColor(new Color(50, 90, 150));
        g.DrawString("🚀", 5, 48);
        if (!original.SequenceEqual(driver.ReadArgb(surface))) throw new Exception("Text tint changed the intrinsic emoji colors.");
        g.Clear(Color.Transparent);
        g.SetColor(new Color(50, 90, 150, 128));
        g.DrawString("🚀", 5, 48);
        int opacity = driver.ReadArgb(surface).Max(p => (int)((uint)p >> 24));
        if (opacity is < 126 or > 129) throw new Exception($"Emoji opacity must follow the text alpha: {opacity}.");
        g.SetColor(Color.White);
        g.Clear(Color.Transparent);
        g.DrawString("♥︎", 5, 48);
        if (driver.ReadArgb(surface).Any(c => ((c >> 16) & 255) != ((c >> 8) & 255)))
            throw new Exception("Text presentation selector must preserve monochrome glyphs.");
        app.Fonts.AtlasBudgetBytes = 0;
        app.Fonts.TrimAtlasCache();
        if (app.Fonts.AtlasBytes != 0) throw new Exception("Unused atlas pages exceeded the end-of-frame budget.");
        g.Clear(Color.Transparent);
        g.DrawString("🚀", 5, 48);
        if (!original.SequenceEqual(driver.ReadArgb(surface))) throw new Exception("Evicted glyphs must render identically when reloaded.");
        g.PrepareForReuse();
    }

    public static void EmojiCoverage()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var reference = new EngineResources(app.Resources).NotoColorEmoji.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(reference.Value.Bytes);
        var run = data.GetRun([face], 32, 0, false);
        using var font = app.Fonts.Create(16);
        using var vectorFile = FontFixture.Open("Noto-COLRv1.ttf");
        using var vectorBytes = new MemoryStream();
        vectorFile.CopyTo(vectorBytes);
        var vectorFace = data.Sources.LoadFace(vectorBytes.ToArray());
        var vectorRun = data.GetRun([vectorFace], 32, 0, false);
        using var vectorFont = new TrueTypeFont(16, 0, new FontStyleDefinition { Font = "vector" }, data, _ => vectorFace);
        // Give every glyph its own clipped 40x40 cell. Read a page at a time to avoid
        // synchronizing the WebGL command queue twice for every Unicode sequence.
        const int cell = 40, columns = 16, capacity = 128;
        using var surface = driver.CreateRenderTarget(columns * cell, capacity * 2 / columns * cell);
        var labels = new List<string>(capacity);
        var graphics = surface.GetGraphics(app.Render);
        graphics.SetFont(font);
        graphics.SetColor(Color.White);
        using var file = FontFixture.Open("emoji-test-18.txt.gz");
        using var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        int count = 0;
        try
        {
            while (reader.ReadLine() is { } line)
            {
                var fields = line.Split('#')[0].Split(';');
                if (fields.Length != 2 || fields[1].Trim() is not ("fully-qualified" or "component")) continue;
                string emoji = string.Concat(fields[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => char.ConvertFromUtf32(Convert.ToInt32(s, 16))));
                var shape = run.Shape(emoji, 0, false);
                if (shape.Count != 1 || !shape.Glyphs[0].Entry.Metrics.Bitmap.Exists)
                    throw new Exception($"Emoji did not resolve to one Noto bitmap: {line}");
                if (labels.Count == 0) graphics.Clear(Color.Transparent);
                DrawCell(emoji, font, labels.Count * 2);
                if (font.GetTextHitMap(emoji).Cells.Count != 1 ||
                    Math.Abs(font.MeasureTextWidth(emoji) - font.MeasureTextWidth("😀")) > 1)
                    throw new Exception($"Default font rendering or caret failed: {line}");
                var vector = vectorRun.Shape(emoji, 0, false);
                if (vector.Count != 1 || vector.Glyphs[0].Entry.Metrics.Paint == null || vector.Cells.Length != 1)
                    throw new Exception($"Emoji did not resolve to one COLR glyph: {line}");
                DrawCell(emoji, vectorFont, labels.Count * 2 + 1);
                labels.Add(line);
                if (labels.Count == capacity) CheckPage();
                count++;
            }
            if (labels.Count > 0) CheckPage();
        }
        finally { graphics.PrepareForReuse(); }
        if (count != 3972) throw new Exception($"Expected 3972 Emoji 18.0 sequences, got {count}.");
        Console.WriteLine($"Rendered {count} Emoji 18.0 sequences in both CBDT and COLR v1.");

        void DrawCell(string emoji, Font selected, int index)
        {
            int x = index % columns * cell, y = index / columns * cell;
            graphics.SetClipRect(x, y, cell, cell);
            graphics.SetFont(selected);
            graphics.DrawString(emoji, x + 4, y + 24);
            graphics.ClearClipRect();
        }

        void CheckPage()
        {
            var pixels = driver.ReadArgb(surface);
            for (int i = 0; i < labels.Count * 2; i++)
            {
                int offset = i / columns * cell * surface.Width + i % columns * cell;
                bool ink = false;
                for (int y = 0; y < cell && !ink; y++, offset += surface.Width)
                    ink = pixels.AsSpan(offset, cell).ContainsAnyExcept(0);
                if (!ink) throw new Exception($"Empty {(i % 2 == 0 ? "CBDT" : "COLR")} glyph: {labels[i / 2]}");
            }
            labels.Clear();
        }
    }

    public static void Variations()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new LooseAssetStorage(FontFixture.Open));
        var reference = app.Resources.Get<FontAsset>(new ResourceId("variation", "Roboto"));
        using var lease = reference.Load();
        if (!lease.Value.GetVariationAxes().Any(a => a.Tag == "wdth")) throw new Exception("Missing width axis.");
        using var regular = app.Fonts.Create(reference, 48);
        using var narrow = app.Fonts.Create(reference, new FontFaceRequest(400, 75), 48);
        using var bold = app.Fonts.Create(reference, new FontFaceRequest(900), 48);
        if (regular.MeasureTextWidth("Wind") <= narrow.MeasureTextWidth("Wind"))
            throw new Exception("Width variation must update horizontal metrics.");
        using var surface = driver.CreateRenderTarget(200, 80);
        var g = surface.GetGraphics(app.Render);
        int[] Render(TrueTypeFont selected)
        {
            g.Clear(Color.Transparent); g.SetFont(selected); g.SetColor(Color.White);
            g.DrawString("Ág", 2, 55);
            return driver.ReadArgb(surface);
        }
        var normal = Render(regular);
        if (normal.SequenceEqual(Render(bold)) || normal.SequenceEqual(Render(narrow)))
            throw new Exception("Simple and compound outlines must vary.");
        var paintRef = app.Resources.Get<FontAsset>(new ResourceId("variation", "PaintFixture"));
        using var paint = app.Fonts.Create(paintRef, 64);
        using var heavy = app.Fonts.Create(paintRef, new FontFaceRequest(900), 64);
        int[] Sample(TrueTypeFont selected, string text, Color color)
        {
            g.Clear(Color.Transparent);
            g.SetFont(selected); g.SetColor(color); g.DrawString(text, 6, 64);
            return driver.ReadArgb(surface);
        }
        var switches = new Dictionary<string, bool> { ["pnum"] = true, ["ss01"] = true, ["liga"] = false };
        using var styled = app.Fonts.Create(reference, new FontFaceRequest { Features = switches }, 48);
        switches.Clear();
        using var tabular = app.Fonts.Create(reference, new FontFaceRequest { Features = new Dictionary<string, bool> { ["tnum"] = true } }, 48);
        if (Math.Abs(tabular.MeasureTextWidth("11") - tabular.MeasureTextWidth("88")) > .01f ||
            Math.Abs(styled.MeasureTextWidth("11") - styled.MeasureTextWidth("88")) < 1 ||
            styled.CharWidth('1') != (int)Math.Ceiling(styled.MeasureTextWidth("1")))
            throw new Exception("Requested digit features must agree across string and single-character measurements.");
        if (Sample(regular, "g", Color.White).SequenceEqual(Sample(styled, "g", Color.White)) ||
            Sample(regular, "fi", Color.White).SequenceEqual(Sample(styled, "fi", Color.White)))
            throw new Exception("ss01 or liga did not change the rendered Roboto glyphs.");
        using var shared = new FontCache(app.Render);
        var featureStyle = FontStyleDefinition.Parse("""{"font":"Roboto","features":{"pnum":true,"ss01":true}}""");
        using var fromStyle = new TrueTypeFont(48, 0, featureStyle, shared, _ => shared.Sources.LoadResidentFace(lease.Value.Bytes));
        using var overridden = new TrueTypeFont(48, 0, featureStyle, shared, _ => shared.Sources.LoadResidentFace(lease.Value.Bytes),
            features: new Dictionary<string, bool> { ["ss01"] = false });
        using var stylePlain = new TrueTypeFont(48, 0, new FontStyleDefinition { Font = "Roboto" }, shared,
            _ => shared.Sources.LoadResidentFace(lease.Value.Bytes));
        if (Sample(stylePlain, "g", Color.White).SequenceEqual(Sample(fromStyle, "g", Color.White)) ||
            !Sample(stylePlain, "g", Color.White).SequenceEqual(Sample(overridden, "g", Color.White)) ||
            overridden.CharWidth('1') != styled.CharWidth('1'))
            throw new Exception("Style features and per-tag overrides must remain isolated in shared layout caches.");
        using var defaultWide = app.Fonts.Create(32, new Dictionary<string, bool> { ["fwid"] = true });
        using var defaultPlain = app.Fonts.Create(32);
        if (defaultWide.StringWidth("A") <= defaultPlain.StringWidth("A"))
            throw new Exception("Default CJK font feature configuration.");
        var basePixels = Sample(paint, "A", Color.White);
        var varied = Sample(heavy, "A", Color.White);
        if (varied.Count(p => p != 0) <= basePixels.Count(p => p != 0) * 1.3)
            throw new Exception("CFF2 blend did not widen the cubic outline at wght=900.");
        var linear = Sample(paint, "B", Color.White);
        var radial = Sample(paint, "C", Color.White);
        var sweep = Sample(paint, "D", Color.White);
        int Pixel(int[] bits, int x, int y) => bits[y * 200 + x];
        int Red(int p) => (p >> 16) & 255;
        int Blue(int p) => p & 255;
        int mid = Pixel(linear, 25, 40);
        if (Red(Pixel(linear, 8, 40)) < 220 || Blue(Pixel(linear, 40, 40)) < 220 ||
            Red(mid) is < 165 or > 205 || Blue(mid) is < 165 or > 205 ||
            Red(Pixel(radial, 25, 39)) < 220 || Blue(Pixel(radial, 8, 39)) < 210 ||
            sweep.Distinct().Count() < 30 || radial.SequenceEqual(sweep))
            throw new Exception($"COLR linear, radial or sweep gradient pixel mismatch: {mid:X8}.");
        var stretched = Sample(heavy, "B", Color.White);
        if (Red(Pixel(stretched, 40, 40)) < 165) throw new Exception("COLR variable gradient endpoint.");
        var tinted = Sample(paint, "E", new Color(30, 180, 40, 128));
        if (tinted.Max(p => (uint)p >> 24) != 128 || tinted.SequenceEqual(Sample(paint, "E", Color.White)))
            throw new Exception("COLR foreground brush and text opacity.");
        if (Sample(paint, "F", Color.White).Count(p => p != 0) <= linear.Count(p => p != 0))
            throw new Exception("Translated COLR composite bounds.");
        using var large = app.Fonts.Create(600);
        using var screen = driver.CreateRenderTarget(680, 720);
        var canvas = screen.GetGraphics(app.Render);
        canvas.Clear(Color.Transparent); canvas.SetFont(large); canvas.SetColor(Color.White);
        canvas.DrawString("国", 10, 600);
        if (large.MeasureTextWidth("国") < 590 || driver.ReadArgb(screen).Count(p => p != 0) < 60_000)
            throw new Exception("600px CJK measurement or large atlas rendering.");
        paint.ScaleX = paint.ScaleY = 8;
        canvas.Clear(Color.Transparent); canvas.SetFont(paint); canvas.DrawString("A", 5, 510);
        if (driver.ReadArgb(screen).Count(p => p != 0) < 70_000) throw new Exception("Zoomed CFF2 outline.");
        canvas.PrepareForReuse();
        g.PrepareForReuse();
    }

    public static void Shape()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        FontFace ScriptFixture(string script)
        {
            using var file = FontFixture.Open($"NotoSans{script}-Regular.ttf");
            using var bytes = new MemoryStream();
            file.CopyTo(bytes);
            return data.Sources.LoadFace(bytes.ToArray());
        }
        var thai = ScriptFixture("Thai");
        var bengali = ScriptFixture("Bengali");
        var myanmar = ScriptFixture("Myanmar");
        int[] Ids(FontFace face, string text) => data.GetRun([face], 48, 0, false).Shape(text, 0, false)
            .Glyphs.Select(g => g.Entry.Metrics.GlyphId).ToArray();
        if (!Ids(thai, "น้ำ").SequenceEqual(Ids(thai, "นํ้า")))
            throw new Exception("Thai SARA AM decomposition and tone order.");
        int[] split = Ids(bengali, "কো");
        if (split.Length != 3 || split[1] != bengali.FindGlyph('ক') || !split.SequenceEqual(Ids(bengali, "কো")))
            throw new Exception("Bengali split matra must surround the base.");
        int[] pre = Ids(myanmar, "ကေ");
        if (pre.Length != 2 || pre[0] != myanmar.FindGlyph('ေ') || pre[1] != myanmar.FindGlyph('က'))
            throw new Exception("Myanmar pre-base vowel order.");
        using var defaults = app.Fonts.Create(28);
        var resources = new EngineResources(app.Resources);
        using var primaryAsset = resources.NotoSansCjk.Load();
        using var unifontAsset = resources.Unifont.Load();
        var primary = data.Sources.LoadResidentFace(primaryAsset.Value.Bytes, 2);
        var fallback = data.Sources.LoadResidentFace(unifontAsset.Value.Bytes);
        using var reference = new TrueTypeFont(28, 0, null, data, _ => primary, [fallback]);
        using var surface = driver.CreateRenderTarget(150, 70);
        var g = surface.GetGraphics(app.Render);
        g.SetColor(Color.White);
        void CheckDefaultGlyphs(string word, TrueTypeFont expected)
        {
            g.Clear(Color.Transparent);
            g.SetFont(defaults);
            g.DrawString(word, 3, 48);
            int[] rendered = driver.ReadArgb(surface);
            g.Clear(Color.Transparent);
            g.SetFont(expected);
            g.DrawString(word, 3, 48);
            if (!rendered.Any(p => p != 0) || !rendered.SequenceEqual(driver.ReadArgb(surface)) ||
                defaults.GetTextHitMap(word).Cells.Count == 0 || defaults.MeasureTextWidth(word) != expected.MeasureTextWidth(word))
                throw new Exception($"Default font pixels or metrics differ from the expected face for {word}.");
        }
        foreach (string word in new[] { "♞", "☺︎", "ا", "א", "क", "น้ำ", "ক্ষি", "မြန်မာ" })
        {
            int scalar = UnicodeScalar.DecodeRune(word, out _).Value;
            if (primary.FindGlyph(scalar) != 0 || fallback.FindGlyph(scalar) == 0) throw new Exception($"Expected Unifont coverage for {word}.");
            CheckDefaultGlyphs(word, reference);
        }
        defaults.StringWidth("\uE000"); // A missing BMP private-use character cannot use Upper.
        if (app.Fonts.LoadedDefaultFontCount != 2) throw new Exception("BMP text should load only CJK and standard Unifont.");

        if (defaults.MeasureTextWidth("\U00018E00") <= 0 || app.Fonts.LoadedDefaultFontCount != 3)
            throw new Exception("The first Jurchen character should load Unifont Upper on demand.");
        using var upperAsset = resources.UnifontUpper.Load();
        var upper = data.Sources.LoadResidentFace(upperAsset.Value.Bytes);
        using var upperReference = new TrueTypeFont(28, 0, null, data, _ => primary, [upper]);
        foreach (string word in new[] { "\U00018E00", "\U00020000", "\U0001F321", "\U0001F321\uFE0E" })
        {
            var rune = UnicodeScalar.DecodeRune(word, out _);
            if (primary.FindGlyph(rune.Value) != 0 || fallback.FindGlyph(rune.Value) != 0 || upper.FindGlyph(rune.Value) == 0)
                throw new Exception($"Expected only Unifont Upper to supply the text glyph U+{rune.Value:X}.");
            if (defaults.RuneWidth(rune) != upperReference.RuneWidth(rune)) throw new Exception($"Incorrect Upper advance for {rune}.");
            CheckDefaultGlyphs(word, upperReference);
            if (app.Fonts.LoadedDefaultFontCount != 3) throw new Exception("Supplementary text should load Upper once and reuse it.");
        }
        g.PrepareForReuse();
        var mixedRun = data.GetRun([primary, fallback, upper], 48, 0, false);
        foreach (var baseText in new[] { "\U00020000", "\U00018e00" })
        {
            string accented = baseText + "\u0301";
            var plain = mixedRun.Shape(baseText, 0, false);
            var combined = mixedRun.Shape(accented, 0, false);
            if (combined.Count != 2 || combined.Cells.Length != 1 || combined.Cells[0].End != accented.Length ||
                combined.Width != plain.Width || combined.Glyphs[1].Entry.Metrics.Face != primary ||
                combined.Glyphs[1].Entry.Metrics.GlyphId != primary.FindGlyph(0x301) ||
                defaults.LayoutText(accented).Width != defaults.LayoutText(baseText).Width)
                throw new Exception("A cross-font accent must share its base's advance and caret cell.");
        }
        var arabic = ScriptFixture("Arabic");
        var hebrew = ScriptFixture("Hebrew");
        var deva = ScriptFixture("Devanagari");
        var run = data.GetRun(new[] { arabic, hebrew, deva }, 48, 0, false);
        var joined = run.Shape("بب", 0, true);
        int[] ids = joined.Glyphs.Select(g => g.Entry.Metrics.GlyphId).ToArray();
        if (!ids.SequenceEqual(new[] { arabic.FindGlyph(0xfe90), arabic.FindGlyph(0xfe91) }))
            throw new Exception("Arabic contextual forms or visual order are incorrect: " + string.Join(',', ids));
        var lamAlef = run.Shape("لا", 0, true);
        foreach (string text in new[] { "لَا", "لَّا" })
        foreach (float reduction in new[] { 0f, .5f })
        {
            var shaped = run.Shape(text, 0, true, advanceReduction: reduction);
            var hit = new TextHitMap(shaped.Cells);
            int middle = text.Length - 1;
            if (hit.Cells.Count != 2 || Math.Abs(hit.CaretX(0) - shaped.Width) > .001f || hit.CaretX(text.Length) != 0 ||
                hit.HitTest(shaped.Width - .01f) != 0 || hit.MoveCaret(new(0), -1).Offset != middle ||
                hit.MoveCaret(new(middle), -1).Offset != text.Length || hit.Selection(0, middle).Count() != 1)
                throw new Exception($"Invalid caret or selection for marked Arabic ligature {text}.");
        }
        if (lamAlef.Count != 1) throw new Exception("Lam-alef ligature.");
        int ligatureId = lamAlef.Glyphs[0].Entry.Metrics.GlyphId;
        var list = arabic.Tables["GDEF"].Offset(8);
        int coverage = list.Offset(0).Coverage(ligatureId);
        var caret = list.Offset(4 + 2 * coverage).Offset(2);
        float expected = caret.I16(2) * 48f / (arabic.Tables["head"].U16(18) * FontCache.Resolution);
        if (coverage < 0 || caret.U16(0) != 1 || lamAlef.Cells.Length != 2 ||
            Math.Abs(new TextHitMap(lamAlef.Cells).CaretX(1) - expected) > .01f)
            throw new Exception($"Arabic RTL ligature caret {expected}, glyph {ligatureId} coverage {coverage}.");

        using var arabicFont = new TrueTypeFont(48, 0, null, data, _ => arabic);
        foreach (string word in new[] { "لا", "لأ", "لإ", "لَا", "بلا", "بَلَا" })
        {
            float width = arabicFont.LayoutText(word).Width;
            var exact = arabicFont.LayoutText(word, width).Lines;
            var narrow = arabicFont.LayoutText(word, width - .1f).Lines;
            var continued = arabicFont.LayoutText(word + " " + word, width).Lines;
            if (arabicFont.LayoutText(word[..^1]).Width <= width ||
                exact.Count != 1 || exact[0].Text != word || exact[0].Width != width ||
                narrow.Count != 2 || !continued.Select(line => line.Text).SequenceEqual(new[] { word, word }))
                throw new Exception($"Wrapping must measure the joined form of {word} at the line boundary.");
        }
        const string joiningWord = "بلا";
        string overflowing = joiningWord + "مممممم";
        float cutoff = arabicFont.LayoutText(joiningWord + "…").Width + .001f;
        if (arabicFont.LayoutText(overflowing, cutoff, false, 1, trimming: TextTrimming.Ellipsis).Lines.Single().Text != joiningWord + "…" ||
            arabicFont.LayoutVerticalText(overflowing, cutoff, 1, trimming: TextTrimming.Ellipsis).Layers[0].Lines.Single().End != joiningWord.Length)
            throw new Exception("Both ellipsis directions must retain the fitting three-letter Arabic prefix.");
        g = surface.GetGraphics(app.Render);
        try
        {
            g.SetFont(arabicFont);
            const int x = 5, y = 58;
            float splitX = x + arabicFont.GetTextHitMap("لا").CaretX(1);
            int[] DrawLigature(string text, bool wrapped)
            {
                g.Clear(Color.Transparent);
                g.SetColor(new(0, 0, 255));
                if (wrapped) g.WriteWordWrapped(new(x, 0, 140, 70), text, -1, -1, true);
                else g.DrawStringColor(text, x, y);
                return driver.ReadArgb(surface);
            }
            foreach (bool wrapped in new[] { false, true })
            {
                var original = DrawLigature("لا", wrapped);
                var tagged = DrawLigature("ل^00FF00^^FF0000^ا", wrapped);
                if (original.Zip(tagged, (a, b) => Math.Abs((a >>> 24) - (b >>> 24))).Max() > 1)
                    throw new Exception("A color change inside a ligature must preserve its pixel coverage.");
                int red = 0, blue = 0;
                for (int pixel = 0; pixel < tagged.Length; pixel++)
                {
                    int color = tagged[pixel];
                    if (color == 0) continue;
                    float center = pixel % surface.Width + .5f;
                    if ((color & 0x00ff0000) != 0 && center < splitX) red++;
                    else if ((color & 0xff) != 0 && center >= splitX) blue++;
                    else throw new Exception("The last color tag at a source offset must paint the correct visual side of an RTL ligature.");
                }
                if (red == 0 || blue == 0)
                    throw new Exception("Both colors must be visible within the same Arabic ligature.");
            }

            var retained = arabicFont.PrepareRun("لا", true, 0);
            TextColorChange[] colors = [new(0, new(0, 0, 255)), new(1, new(255, 0, 0))];
            int[] DrawSnapshot()
            {
                g.Clear(Color.Transparent);
                new TextDrawing(g).DrawColored(retained, x, y, colors);
                return driver.ReadArgb(surface);
            }
            var snapshot = DrawSnapshot();
            int redPixel = Array.FindIndex(snapshot, pixel => (pixel & 0x00ff0000) != 0);
            if (redPixel < 0) throw new Exception("The retained ligature must paint its tagged color.");
            var clip = new FRect(redPixel % surface.Width, redPixel / surface.Width, 1, 1);
            g.SetClipRect(clip);
            var clipped = DrawSnapshot();
            if (clipped[redPixel] == 0 || clipped.Count(pixel => pixel != 0) != 1 || g.ClippingRectangle != clip)
                throw new Exception("A color slice must stay inside the graphics clip.");
            arabicFont.ScaleX = arabicFont.ScaleY = 2;
            arabicFont.AdvanceReduction = 3;
            arabicFont.Ascent += 8;
            arabicFont.EnableLayer(0, false);
            if (!DrawSnapshot().SequenceEqual(clipped))
                throw new Exception("A retained and clipped color slice must use its original drawing state.");
            g.ClearClipRect();
            if (!DrawSnapshot().SequenceEqual(snapshot))
                throw new Exception("A retained colored glyph must keep its shaping, scale, ascent and layer visibility.");
        }
        finally { g.PrepareForReuse(); }

        var vowel = run.Shape("कि", 0, true);
        if (vowel.Count != 2 || vowel.Glyphs[^1].Entry.Metrics.GlyphId != deva.FindGlyph('क') ||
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
