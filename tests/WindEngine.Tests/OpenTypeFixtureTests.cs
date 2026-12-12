using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Globalization;
using System.IO.Compression;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Fonts.ColorGlyphs.Svg;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Rasterization;
using WindEngine.Resources;
using WindEngine.Text;
using WindEngine.Text.Shaping;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Shaping.Scripts;
using WindEngine.Text.Unicode;

internal static class OpenTypeFixtureTests
{
    private static readonly FontFeatureSettings Features = FontFeatureSettings.Create(null, new Dictionary<string, bool> { ["test"] = true });

    public static void Cff2Overlap()
    {
        using var input = FontFixture.Open("Cff2OverlapFixture.otf");
        using var copy = new MemoryStream();
        input.CopyTo(copy);
        byte[] bytes = copy.ToArray();
        var asset = new FontAsset(bytes);
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        var resource = FontFixture.Mount(app.Resources, "cff2-overlap", "Cff2OverlapFixture.otf");
        using var surface = driver.CreateRenderTarget(20, 14);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);

        // FreeType 2.13.2 with FT_LOAD_NO_HINTING and FT_OUTLINE_OVERLAP, at 16 ppem.
        foreach (int weight in new[] { 400, 650, 900 })
        {
            byte[] instance = FontVariations.Instantiate(asset, new Dictionary<string, float> { ["wght"] = weight },
                out var location, out _, out bool cff2Outlines);
            using var face = new FontFace(instance ?? bytes, location: location, cff2Outlines: instance != null && cff2Outlines);
            foreach (char glyph in "AB")
            {
                var metric = face.GetMetrics(face.FindGlyph(glyph), 16);
                int width = glyph == 'A' ? 11 + (weight - 400) / 125 : 11;
                if ((metric.X, metric.Y, metric.Width, metric.Height, metric.Advance) != (1, -12, width, 12, 16f))
                    throw new Exception($"CFF2 glyph {glyph} at wght={weight} disagrees with FreeType's bitmap bounds or advance.");
                var pixels = new byte[width * 12];
                face.Rasterize(metric, pixels, width, 0);
                Check(0, 0, 48);
                Check(5, 0, 64);
                Check(width - 1, 0, 16);
                Check(0, 2, 192);
                Check(5, 2, 255);
                Check(5, 5, glyph == 'A' ? 255 : 0);
                Check(width - 1, 2, 64);

                void Check(int x, int y, int expected)
                {
                    int coverage = pixels[y * width + x];
                    if (Math.Abs(coverage - expected) > 15)
                        throw new Exception($"CFF2 glyph {glyph} at wght={weight} has coverage {coverage} at ({x}, {y}). FreeType gives {expected}.");
                }
            }

            using var font = app.Fonts.Create(resource, new FontFaceRequest(weight), 8);
            canvas.SetFont(font);
            int overlap = DrawTopEdge(font.LayoutText("A")), control = DrawTopEdge(font.LayoutText("B"));
            if (overlap == 0 || overlap != control)
                throw new Exception($"Catalog-rendered CFF2 edge at wght={weight} has coverage {overlap} against {control} for the single contour.");
        }
        canvas.PrepareForReuse();

        int DrawTopEdge(TextLayout layout)
        {
            canvas.Clear(Color.Transparent);
            canvas.DrawText(layout, 2, 2);
            return (int)((uint)driver.ReadArgb(surface)[2 * surface.Width + 6] >> 24);
        }
    }

    public static void CollectionFaces()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        using var surface = driver.CreateRenderTarget(200, 100);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        foreach (var (collection, standalone, index, text) in new[] {
            ("CollectionPaint", "PaintFixture", 1, "AB"), ("CollectionLayout", "VariableLayout", 2, "AA") })
        {
            var packed = app.Resources.Get<FontAsset>(new ResourceId("variation", collection));
            var single = app.Resources.Get<FontAsset>(new ResourceId("variation", standalone));
            using var member = packed.Load();
            using var original = single.Load();
            if (member.Value.FaceIndex != index || !member.Value.GetVariationAxes().SequenceEqual(original.Value.GetVariationAxes()))
                throw new Exception($"Selected the wrong axes for collection member {index}.");
            int[] prior = null;
            foreach (int weight in new[] { 400, 900 })
            {
                using var expected = app.Fonts.Create(single, new FontFaceRequest(weight), 64);
                using var actual = app.Fonts.Create(packed, new FontFaceRequest(weight), 64);
                int[] Render(TrueTypeFont font)
                {
                    var layout = font.LayoutText(text);
                    canvas.Clear(Color.Transparent); canvas.SetFont(font); canvas.DrawText(layout, 2, 2);
                    return driver.ReadArgb(surface);
                }
                var pixels = Render(actual);
                if (actual.MeasureTextWidth(text) != expected.MeasureTextWidth(text) || !pixels.SequenceEqual(Render(expected)) ||
                    !pixels.Any(p => p != 0) || prior != null && pixels.SequenceEqual(prior))
                    throw new Exception($"TTC member {index} at wght={weight} differs from the independently imported face or ignored its axis.");
                prior = pixels;
            }
        }
        canvas.PrepareForReuse();
    }

    public static void PointAttachedOutlines()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var archive = new ZipArchive(FontFixture.Open("PointAttachments.zip"));
        const string package = "point-attachments";
        app.Resources.MountAssetCatalog(package, "point-attachments.catalog", new WindEngine.Assets.LooseAssetStorage(OpenAsset));
        using var surface = driver.CreateRenderTarget(240, 135);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        foreach (var (actualName, weight, expectedName) in new[]
        {
            ("Static", 0, "FlatDefault"), ("Variable", 400, "FlatDefault"), ("Variable", 900, "FlatHeavy")
        })
        {
            using var actual = Open(actualName, weight);
            using var expected = Open(expectedName);
            foreach (string text in new[] { "A", "B", "C", "ABC" })
            {
                var expectedInk = Draw(expected, text);
                if (!expectedInk.Any(pixel => pixel != 0) || !Draw(actual, text).SequenceEqual(expectedInk))
                    throw new Exception($"{actualName} {weight} {text} did not match the independently flattened outline.");
            }
        }
        foreach (var (name, weight, text, error) in new[]
        {
            ("InvalidPoint", 400, "A", "Invalid TrueType composite point attachment"),
            ("InvalidPoint", 900, "A", "Invalid TrueType composite point attachment"),
            ("InvalidComponent", 0, "A", "Invalid TrueType component glyph ID"),
            ("CyclicComponent", 0, "C", "Composite glyph nesting too deep")
        })
        {
            try
            {
                using var malformed = Open(name, weight);
                Draw(malformed, text);
            }
            catch (InvalidDataException ex) when (ex.Message.Contains(error, StringComparison.Ordinal)) { continue; }
            throw new Exception($"Invalid TrueType composite {name} at {weight} was accepted.");
        }
        canvas.PrepareForReuse();

        Stream OpenAsset(string name)
        {
            using var packed = archive.GetEntry(name).Open();
            var bytes = new MemoryStream();
            packed.CopyTo(bytes);
            bytes.Position = 0;
            return bytes;
        }

        TrueTypeFont Open(string name, int weight = 0)
        {
            var resource = app.Resources.Get<FontAsset>(new ResourceId(package, name));
            return weight == 0 ? app.Fonts.Create(resource, 100) : app.Fonts.Create(resource, new FontFaceRequest(weight), 100);
        }

        int[] Draw(TrueTypeFont font, string text)
        {
            var layout = font.LayoutText(text);
            if (Math.Abs(layout.Width - 60 * text.Length) > .01f || Math.Abs(font.MeasureTextWidth(text) - layout.Width) > .01f)
                throw new Exception($"Incorrect imported composite advance for {text}.");
            canvas.Clear(Color.Transparent);
            canvas.SetFont(font);
            canvas.DrawText(layout, 8, 8);
            return driver.ReadArgb(surface);
        }
    }

    public static void CompositeTransforms()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        var asset = FontFixture.Mount(app.Resources, "composite-transform", "CompositeTransformFixture.ttf");
        // Pack corresponding glyphs at the same UVs. Linear filtering at different atlas
        // offsets can round differently on WebGL even when the source coverage is identical.
        using var reference = app.Fonts.Create(asset, 100);
        using var font = app.Fonts.Create(asset, 100);
        using var screen = driver.CreateRenderTarget(160, 140);
        var canvas = screen.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        try
        {
            foreach (char letter in "ABCDEF")
            {
                string composite = letter.ToString(), flat = char.ToLowerInvariant(letter).ToString();
                int[] expected = Draw(reference, flat), actual = Draw(font, composite);
                if (!expected.Any(pixel => pixel != 0) || !expected.SequenceEqual(actual) ||
                    font.GetRenderBounds(composite) != reference.GetRenderBounds(flat))
                    throw new Exception($"Transformed composite {letter} painted {actual.Count(p => p != 0)} pixels. " +
                        $"The independently expanded outline painted {expected.Count(p => p != 0)}.");
            }
        }
        finally { canvas.PrepareForReuse(); }

        int[] Draw(TrueTypeFont face, string value)
        {
            var layout = face.LayoutText(value);
            if (layout.Width != 75 || layout.Selection(0, 1).Single().Width != 75 || layout.HitTestCaret(60, 0).Offset != 1)
                throw new Exception($"Composite outline metrics and editing stops differ for {value}.");
            canvas.Clear(Color.Transparent);
            canvas.DrawText(layout, 16, 10);
            return driver.ReadArgb(screen);
        }
    }

    public static void PhantomPointAttachments()
    {
        using var archive = new ZipArchive(FontFixture.Open("PhantomAttachments.zip"));
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        foreach (var (name, weight, flat, characters) in new[]
        {
            ("Static", 0, "FlatDefault", "ABCDEF"), ("Variable", 400, "FlatDefault", "ABCDEF"),
            ("Variable", 900, "FlatHeavy", "ABCDEF"), ("VariableGvar", 900, "FlatHeavy", "ABC")
        })
        {
            var actual = Open(name, weight);
            var expected = Open(flat);
            foreach (char character in characters)
            {
                int actualId = actual.FindGlyph(character), expectedId = expected.FindGlyph(character);
                var glyph = actual.GetMetrics(actualId, 1000);
                var reference = expected.GetMetrics(expectedId, 1000);
                if ((glyph.X, glyph.Y, glyph.Width, glyph.Height) != (reference.X, reference.Y, reference.Width, reference.Height))
                    throw new Exception($"Phantom-point bounds differed for {name} {weight} {character}.");
                var expectedMetrics = name == "VariableGvar" ? character switch
                {
                    'A' => (620f, 900, 455),
                    'B' => (640f, 900, 400),
                    _ => (620f, 925, 375)
                } : (reference.Advance, expected.Tables.Advance(expectedId, true), expected.VerticalOrigin(expectedId));
                if ((glyph.Advance, actual.Tables.Advance(actualId, true), actual.VerticalOrigin(actualId)) != expectedMetrics)
                    throw new Exception($"Layout metrics differed for {name} {weight} {character}.");

                byte[] pixels = new byte[glyph.Width * glyph.Height], referencePixels = new byte[pixels.Length];
                actual.Rasterize(glyph, pixels, glyph.Width, 0);
                expected.Rasterize(reference, referencePixels, reference.Width, 0);
                if (!referencePixels.Any(pixel => pixel != 0) || !pixels.SequenceEqual(referencePixels))
                    throw new Exception($"Phantom-point placement differed from the flattened outline for {name} {weight} {character}.");
            }
        }
        foreach (var (name, character) in new[] { ("ForwardReference", 'B'), ("OutOfRange", 'A'), ("FirstComponent", 'A') })
        {
            var face = Open(name);
            var glyph = face.GetMetrics(face.FindGlyph(character), 1000);
            try { face.Rasterize(glyph, new byte[glyph.Width * glyph.Height], glyph.Width, 0); }
            catch (InvalidDataException ex) when (ex.Message.Contains("Invalid TrueType composite point attachment", StringComparison.Ordinal)) { continue; }
            throw new Exception($"Invalid phantom-point attachment {name} was accepted.");
        }

        FontFace Open(string name, int weight = 0)
        {
            using var entry = archive.GetEntry(name + ".ttf").Open();
            using var copy = new MemoryStream();
            entry.CopyTo(copy);
            var bytes = copy.ToArray();
            if (weight != 0 && FontVariations.Instantiate(new FontAsset(bytes), new Dictionary<string, float> { ["wght"] = weight },
                out var location, out var phantoms) is { } instance)
                return data.Sources.LoadFace(instance, location: location, phantoms: phantoms);
            return data.Sources.LoadFace(bytes);
        }
    }

    public static void MixedPresentation()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var reference = app.Resources.Get<FontAsset>(new ResourceId("variation", "Presentation"));
        using var font = app.Fonts.Create(reference, 50);
        using var screen = driver.CreateRenderTarget(180, 120);
        var g = screen.GetGraphics(app.Render);
        g.SetFont(font);
        g.SetColor(Color.White);
        foreach (var (text, width, expectedColor) in new[] { ("☺️", 20, true), ("☺︎", 20, false), ("😀︎", 35, false), ("😀️", 0, true), ("☺️", 20, true) })
        {
            var layout = font.LayoutText(text);
            if (font.MeasureTextWidth(text) != layout.Width || width != 0 && Math.Abs(layout.Width - width) > .01f)
                throw new Exception($"Presentation of {text} measured {layout.Width}, expected {width}.");
            g.Clear(Color.Transparent);
            g.DrawText(layout, 6, 6);
            var pixels = driver.ReadArgb(screen).Where(p => ((uint)p >> 24) > 128).ToArray();
            bool colored = pixels.Any(p => (p & 255) != (p >> 8 & 255) || (p & 255) != (p >> 16 & 255));
            if (pixels.Length == 0 || colored != expectedColor) throw new Exception($"Wrong presentation for {text}.");
        }
        var vertical = font.LayoutVerticalText("一一", maxHeight: 80);
        var selected = vertical.Selection(1, 2).Single();
        var bracket = font.LayoutVerticalText("〈");
        if (vertical.Layers[0].Columns != 1 || vertical.Height != 80 || vertical.Layers[0].Glyphs[0].Y != 45 ||
            selected.Y != 40 || selected.Height != 40 || vertical.GetCaretPosition(new(1)).Y != 40 ||
            vertical.HitTestCaret(2, 79).Offset != 2 || bracket.Height != 20 || !bracket.Layers[0].Glyphs[0].Clockwise)
            throw new Exception($"COLR vertical advance, origin or orientation used the paint layer: height {vertical.Height}, bracket {bracket.Height}.");
        g.PrepareForReuse();
    }

    public static void SubstitutedPresentation()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var archive = new ZipArchive(FontFixture.Open("ShapedPresentation.zip"));
        FontFace Read(string name)
        {
            using var stream = archive.GetEntry(name + ".ttf").Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return data.Sources.LoadFace(bytes.ToArray());
        }
        var primary = Read("Primary");
        var fallback = Read("Fallback");
        using var surface = driver.CreateRenderTarget(150, 80);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        foreach (bool enabled in new[] { true, false })
        {
            var style = new FontStyleDefinition { Font = "Primary", Fallback = ["Fallback"], Features = new() { ["ccmp"] = enabled, ["pres"] = enabled } };
            using var font = new TrueTypeFont(50, 0, style, data, id => id == "Primary" ? primary : fallback);
            foreach (var (input, fallbackWidth) in new[] { ("☺\ufe0f", 20f), ("கெ\ufe0f", 40f) })
            {
                var paragraph = font.LayoutText(input);
                float width = enabled ? 27.5f : fallbackWidth;
                canvas.SetFont(font);
                canvas.Clear(Color.Transparent);
                canvas.DrawText(paragraph, 5, 5);
                int pixel = driver.ReadArgb(surface).First(p => ((uint)p >> 24) >= 128);
                int blue = pixel & 255, red = pixel >> 16 & 255;
                if ((blue > red) != enabled || Math.Abs(paragraph.Width - width) > .01f ||
                    Math.Abs(font.MeasureTextWidth(input) - width) > .01f ||
                    Math.Abs(paragraph.Selection(0, input.Length).Sum(r => r.Width) - width) > .01f ||
                    paragraph.HitTestCaret(width * .75f, 0).Offset != input.Length)
                    throw new Exception($"Shaped fallback for {input}, features={enabled}: width {paragraph.Width}, pixel {pixel:x8}.");
            }
            var vertical = font.LayoutVerticalText("一\ufe0f");
            canvas.Clear(Color.Transparent);
            canvas.DrawText(vertical, 6, 6);
            int upright = driver.ReadArgb(surface).First(p => ((uint)p >> 24) >= 128);
            if ((upright & 255) <= (upright >> 16 & 255) || font.MeasureTextWidth("一\ufe0f") != 20 ||
                Math.Abs(vertical.Selection(0, 2).Single().Height - vertical.Height) > .01f)
                throw new Exception("Vertical alternate and horizontal fallback chose inconsistent presentations.");
        }
        canvas.PrepareForReuse();
    }

    public static void ContextualPresentation()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var archive = new ZipArchive(FontFixture.Open("ContextualPresentation.zip"));
        FontFace Read(string name)
        {
            using var stream = archive.GetEntry(name + ".ttf").Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return data.Sources.LoadFace(bytes.ToArray());
        }
        var primary = Read("Primary");
        var fallback = Read("Fallback");
        using var surface = driver.CreateRenderTarget(120, 80);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        foreach (bool enabled in new[] { true, false })
        {
            var style = new FontStyleDefinition { Font = "Primary", Fallback = ["Fallback"], Features = new() { ["ss01"] = enabled, ["ss02"] = enabled } };
            using var font = new TrueTypeFont(50, 0, style, data, id => id == "Primary" ? primary : fallback);
            canvas.SetFont(font);
            Check(font.LayoutText("a\ufe0fb"), font.MeasureTextWidth("a\ufe0fb"), 0, 2, enabled ? 30 : 20, enabled ? 0x0000ff : 0xff0000);
            Check(font.LayoutText("\u05d0\ufe0f\u05d1"), font.MeasureTextWidth("\u05d0\ufe0f\u05d1"), 0, 2, enabled ? 30 : 20, enabled ? 0x0000ff : 0xff0000, rtl: true);
            Check(font.LayoutText("ba\ufe0e"), font.MeasureTextWidth("ba\ufe0e"), 1, 3, enabled ? 20 : 25, 0xffffff);
            Check(font.LayoutText("a\ufe0f"), font.MeasureTextWidth("a\ufe0f"), 0, 2, 20, 0xff0000, surroundings: 0);
            // The primary can paint a in context, but b's own selector moves it to the fallback.
            // Re-shaping the resulting segments must then move a to the fallback too.
            Check(font.LayoutText("a\ufe0fb\ufe0f"), font.MeasureTextWidth("a\ufe0fb\ufe0f"), 0, 2, 20, 0xff0000, surroundings: 22.5f);
            Check(font.LayoutText("a\ufe0fb\ufe0f"), font.MeasureTextWidth("a\ufe0fb\ufe0f"), 2, 4, 22.5f, 0xff0000, surroundings: 20);
        }
        var rangedStyle = new FontStyleDefinition { Font = "Primary", Fallback = ["Fallback"] };
        using var ranged = new TrueTypeFont(50, 0, rangedStyle, data, id => id == "Primary" ? primary : fallback);
        canvas.SetFont(ranged);
        TextFeatureRange[] enabledOnA = [new("ss01", 1, 2, 1)];
        TextFeatureRange[] enabledOnB = [new("ss01", 1, 4, 1)];
        const string offsetInput = "bba\ufe0fb";
        Check(ranged.LayoutText(offsetInput, enabledOnA), ranged.MeasureTextWidth(offsetInput, enabledOnA), 2, 4, 30, 0x0000ff, surroundings: 75);
        Check(ranged.LayoutText(offsetInput, enabledOnB), ranged.MeasureTextWidth(offsetInput, enabledOnB), 2, 4, 20, 0xff0000, surroundings: 75);
        canvas.PrepareForReuse();

        void Check(TextLayout layout, float measured, int start, int end, float selectedWidth, int expectedColor, bool rtl = false, float surroundings = 25)
        {
            canvas.Clear(Color.Transparent);
            canvas.DrawText(layout, 5, 5);
            var selection = layout.Selection(start, end).Single();
            float expectedWidth = surroundings + selectedWidth;
            float left = layout.GetCaretPosition(new(start)).X, right = layout.GetCaretPosition(new(end)).X;
            if (rtl) (left, right) = (right, left);
            bool correctInk = false;
            var readback = driver.ReadArgb(surface);
            for (int y = 0; y < surface.Height; y++)
                for (int x = (int)selection.X + 5; x < (int)(selection.X + selection.Width) + 5; x++)
                {
                    int pixel = readback[y * surface.Width + x];
                    correctInk |= (uint)pixel >> 24 > 128 && (pixel & 0xffffff) == expectedColor;
                }
            if (!correctInk || Math.Abs(measured - expectedWidth) > .01f || Math.Abs(layout.Width - expectedWidth) > .01f ||
                Math.Abs(selection.Width - selectedWidth) > .01f || Math.Abs(selection.X - left) > .01f || Math.Abs(right - left - selectedWidth) > .01f ||
                layout.HitTestCaret(left + selectedWidth * .25f, 0).Offset != ((rtl) ? end : start) ||
                layout.HitTestCaret(right - selectedWidth * .25f, 0).Offset != ((rtl) ? start : end))
                throw new Exception($"Adjacent grapheme presentation for {layout.Lines[0].Text}: measured {measured}, layout {layout.Width}, selection {selection}, expected {expectedWidth} with {expectedColor:x6} ink.");
        }
    }

    public static void RequiredFeatures()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("RequiredFeaturesFixture.ttf");
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        var face = data.Sources.LoadFace(copy.ToArray());
        foreach (bool specify in new[] { false, true })
        {
            var requested = specify ? new Dictionary<string, bool> { ["XREQ"] = false, ["YREQ"] = false } : null;
            using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Required" }, data, _ => face, features: requested);
            // The required substitution feeds the optional ligature. Required GPOS adjusts only the single form.
            if (font.MeasureTextWidth("A") != 65 || font.LayoutText("AA").Width != 40)
                throw new Exception("Language system required features must feed optional lookups and run once.");
        }
    }

    public static void AlternateValues()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var resource = app.Resources.Get<FontAsset>(new ResourceId("variation", "Alternates"));
        using var surface = driver.CreateRenderTarget(160, 120);
        var g = surface.GetGraphics(app.Render);
        var images = new Dictionary<int, int[]>();
        foreach (var (tag, value, width) in new[] { ("cv01", 0, 80), ("cv01", 1, 95), ("cv01", 2, 100), ("cv01", 3, 110), ("cv01", 4, 80), ("cv02", 2, 100) })
        {
            var values = new Dictionary<string, int> { [tag] = value };
            using var font = app.Fonts.Create(resource, new FontFaceRequest { Features = new Dictionary<string, bool> { [tag] = true }, FeatureValues = values }, 100);
            values[tag] = 0;
            var layout = font.LayoutText("AB");
            if (layout.Width != width || font.MeasureTextWidth("AB") != width || layout.GetCaretPosition(new(2)).X != width ||
                layout.Selection(0, 2).Single().Width != width || tag == "cv02" && font.MeasureTextWidth("A") != 50)
                throw new Exception($"Feature {tag}={value}: expected advance {width}, got {layout.Width}.");
            g.SetFont(font); g.SetColor(Color.White); g.Clear(Color.Transparent); g.DrawText(layout, 4, 4);
            var pixels = driver.ReadArgb(surface);
            if (!pixels.Any(p => p != 0) || images.TryGetValue(width, out var same) && !pixels.SequenceEqual(same) ||
                images.Any(pair => pair.Key != width && pair.Value.SequenceEqual(pixels)))
                throw new Exception($"Feature {tag}={value} selected the wrong outline.");
            images[width] = pixels;
        }
        g.PrepareForReuse();
    }

    public static void FeatureRanges()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var asset = app.Resources.Get<FontAsset>(new ResourceId("variation", "Alternates"));
        using var font = app.Fonts.Create(asset, 100);
        TextFeatureRange[] choices = [new("cv01", 1, 1, 3), new("cv01", 2, 1, 2), new("cv01", 3, 3, 1)];
        var text = "A🄰AB";
        var layout = font.LayoutText(text, choices);
        if (font.MeasureTextWidth(text, choices) != layout.Width || !ReferenceEquals(layout, font.LayoutText(text, choices.ToArray())))
            throw new Exception("Equivalent feature ranges did not reuse the measured layout.");
        choices[1] = new("cv01", 0, 1, 2);
        if (layout.Width != 230 || layout.GetCaretPosition(new(3)).X != 120 || layout.HitTestCaret(119, 0).Offset != 3 ||
            layout.Selection(1, 4).Single().Width != 150 || font.LayoutText(text, choices).Width != 210 || font.LayoutText(text).Width != 180)
            throw new Exception("Feature-range precedence, UTF-16 offsets or retained geometry.");
        using var target = driver.CreateRenderTarget(260, 120);
        var g = target.GetGraphics(app.Render); g.SetColor(Color.White);
        g.SetFont(font); g.DrawText(layout, 0, 0); var pixels = driver.ReadArgb(target);
        g.Clear(Color.Transparent);
        int x = 0;
        foreach (var (letter, value, width) in new[] { ("A", 0, 50), ("🄰", 2, 70), ("A", 3, 80), ("B", 0, 30) })
        {
            using var single = app.Fonts.Create(asset, new FontFaceRequest { FeatureValues = new Dictionary<string, int> { ["cv01"] = value } }, 100);
            g.SetFont(single); g.DrawText(single.LayoutText(letter), x, 0); x += width;
        }
        if (!pixels.Any(p => p != 0) || !pixels.SequenceEqual(driver.ReadArgb(target))) throw new Exception("A scoped retained run painted the wrong alternate.");
        g.PrepareForReuse();
        var wrapped = font.LayoutText("AAAA", [new("cv01", 2, 2, 2)], 125);
        var hard = font.LayoutText("AA\nAA", [new("cv01", 2, 3, 2)]);
        var bidi = font.LayoutText("\u202bAA\u202cAA", [new("cv01", 2, 4, 2)], paragraphDirection: TextParagraphDirection.RightToLeft);
        var tabs = font.LayoutText("A\tA", [new("cv01", 2, 2, 1)]);
        float candidate = font.LayoutText("A…", [new("cv01", 2, 0, 1)]).Width;
        var trimmed = font.LayoutText("B\nAAAAA", [new("cv01", 2, 2, 5)], candidate, maxLines: 2, trimming: TextTrimming.Ellipsis);
        if (!wrapped.Lines.Select(l => l.Width).SequenceEqual([100f, 70f, 70f]) ||
            !hard.Lines.Select(l => l.Width).SequenceEqual([100f, 140f]) || bidi.Width != 240 ||
            Math.Abs(tabs.Width - tabs.GetCaretPosition(new(2)).X - 70) > .01f ||
            trimmed.Lines[^1].Text != "A…" || Math.Abs(trimmed.Lines[^1].Width - candidate) > .01f)
            throw new Exception($"Scoped layout widths: wrapped [{string.Join(',', wrapped.Lines.Select(l => l.Width))}], hard [{string.Join(',', hard.Lines.Select(l => l.Width))}], bidi {bidi.Width}, tab {tabs.Width - tabs.GetCaretPosition(new(2)).X}, trimmed '{trimmed.Lines[^1].Text}' {trimmed.Lines[^1].Width}, expected candidate {candidate:R}.");
        if (font.LayoutText("AB", [new("cv02", 2, 0, 1)]).Width != 100 ||
            font.LayoutText("BA").Width != 35 || font.LayoutText("BA", [new("liga", 0, 1, 1)]).Width != 80 ||
            font.LayoutText("BB").Width != 55 || font.LayoutText("BB", [new("kern", 0, 1, 1)]).Width != 60)
            throw new Exception("Feature ranges must preserve outside context and mask participating ligature and kerning inputs.");
        var vertical = font.LayoutVerticalText("AAAA", [new("cv01", 2, 2, 2)], maxHeight: 125, order: VerticalColumnOrder.LeftToRight);
        var edge = vertical.GetCaretPosition(new(4));
        if (font.MeasureVerticalText("AAAA", [new("cv01", 2, 2, 2)], 125, order: VerticalColumnOrder.LeftToRight).Y != vertical.Height ||
            !ReferenceEquals(vertical, font.LayoutVerticalText("AAAA", [new("cv01", 2, 2, 2)], 125, order: VerticalColumnOrder.LeftToRight)) ||
            vertical.Layers[0].Columns != 3 || vertical.Height != 100 || edge.Y != 70 || vertical.HitTestCaret(edge.X, edge.Y).Offset != 4 ||
            vertical.Selection(2, 4).Sum(r => r.Height) != 140)
            throw new Exception("Scoped sideways glyphs lost their advances, caret or selection geometry across columns.");
    }

    public static void MarkLookupOrder()
    {
        CheckShaping("MarkLookupOrder.zip", 4, checkLtrCells: true);
        using var file = FontFixture.Open("MarkLookupOrder.zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry("MarkOrder.ttf").Open();
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        using var face = new FontFace(bytes.ToArray());
        foreach (int baseId in new[] { 1, 2 })
        {
            List<ShapedGlyph> glyphs = [new(baseId, 64 + baseId, 0, 3), new(3, 0x338, 0, 3), new(4, 0x307, 0, 3)];
            var shaper = new OpenTypeShaper(face.Tables, "latn", null, true, glyphs, vertical: true);
            shaper.ApplyPositioning();
            int early = baseId == 2 ? 50 : 0;
            if (glyphs[1].X != 305 + early || glyphs[2].X != 340 + early || glyphs[2].AttachedTo != glyphs[1])
                throw new Exception("Vertical positioning must capture the horizontal offset when each mark attaches.");
        }
    }

    public static void ExpandedMarkAttachment()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        var resource = FontFixture.Mount(app.Resources, "expanded-marks", "ExpandedMarkAttachmentFixture.ttf");
        using var font = app.Fonts.Create(resource, 100);
        using var surface = driver.CreateRenderTarget(140, 130);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        try
        {
            // HarfBuzz 15.0.0 glyph positions at 1000 units per em, scaled to 100 px.
            Check("A\u0338", 63, (0, 0, 0), (1, 45, 0), (5, 26, -60));
            Check("B\u0338", 60, (0, 0, 0), (2, 45, 0), (5, 55, -65));
            Check("C\u0338", 92, (3, 0, 0), (1, 74, 0), (5, 56, -65));
            Check("D\u0338", 63, (0, 0, 0), (4, 45, 0), (1, 45, 0), (5, 63, 0));
            Check("E\u0338", 81, (0, 0, 0), (1, 45, 0), (1, 63, 0), (5, 26, -60));
        }
        finally { canvas.PrepareForReuse(); }

        void Check(string text, int width, params (int Alias, int X, int Y)[] expected)
        {
            var layout = font.LayoutText(text);
            float measured = font.MeasureTextWidth(text);
            if (Math.Abs(layout.Width - width) > .001f || Math.Abs(measured - width) > .001f)
                throw new Exception($"Expanded mark layout for {text} must have advance {width}. Got layout {layout.Width} and measurement {measured}.");
            var caret = layout.GetCaretPosition(new(text.Length));
            if (Math.Abs(caret.X - width) > .001f || layout.HitTestCaret(caret.X, caret.Y).Offset != text.Length)
                throw new Exception($"Expanded mark layout for {text} must end with a caret at {width}. Got {caret}.");

            const int originX = 12, originY = 16;
            canvas.Clear(Color.Transparent);
            canvas.DrawText(layout, originX, originY);
            int[] pixels = driver.ReadArgb(surface);
            canvas.Clear(Color.Transparent);
            foreach (var (alias, x, y) in expected)
                canvas.DrawText(font.LayoutText(((char)(0xE000 + alias)).ToString()), originX + x, originY + y);
            if (!pixels.Any(pixel => pixel != 0) || !driver.ReadArgb(surface).SequenceEqual(pixels))
                throw new Exception($"Expanded mark attachment for {text} must paint at the independent HarfBuzz positions.");
        }
    }

    public static void SharedPositioning()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("SharedPositioningFixture.ttf");
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        var face = data.Sources.LoadFace(copy.ToArray());
        foreach (var (kern, dist, width, x, y) in new[] {
            (true, true, 45, 30, -70), (true, false, 45, 10, -50), (false, true, 45, 30, -70), (false, false, 40, 10, -50) })
        {
            var features = new Dictionary<string, bool> { ["kern"] = kern, ["dist"] = dist };
            using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "Position" }, data, _ => face, features: features);
            var layout = data.GetRun([face], 200, 0, false, features: FontFeatureSettings.Create(null, features)).Shape("A\u0338", 0, false);
            var mark = layout.Glyphs.Last();
            if (font.MeasureTextWidth("A\u0338") != width || layout.Width != width || mark.X != x || mark.Y != y)
                throw new Exception($"GPOS kern={kern} dist={dist} expected {width}/{x}/{y}, got {layout.Width}/{mark.X}/{mark.Y}.");
        }
    }

    public static void LegacyKerning()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("LegacyKerning.zip");
        using var archive = new ZipArchive(file);
        foreach (var (name, legacyWidth) in new[] { ("private", 110), ("windows", 105), ("apple", 103) })
        {
            using var source = archive.GetEntry(name + ".ttf").Open();
            using var copy = new MemoryStream();
            source.CopyTo(copy);
            var face = data.Sources.LoadFace(copy.ToArray());
            foreach (var (kern, custom) in new[] { (true, false), (false, false), (true, true), (false, true) })
            {
                var features = new Dictionary<string, bool> { ["kern"] = kern, ["XTST"] = custom };
                using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = name }, data, _ => face, features: features);
                float expected = (kern ? legacyWidth : 110) - (custom ? 15 : 0);
                if (font.MeasureTextWidth("AB") != expected || font.LayoutText("AB").Width != expected || font.MeasureTextWidth("BA") != 110)
                    throw new Exception($"Legacy {name} kern={kern} private={custom}: expected {expected}, got {font.MeasureTextWidth("AB")}.");
            }
        }
    }

    public static void VerticalLegacyKerning()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("VerticalLegacyKerning.zip");
        using var archive = new ZipArchive(file);
        using var surface = driver.CreateRenderTarget(248, 224);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        const string pair = "一二", chain = "一二三";
        try
        {
            foreach (var (name, horizontal) in new[] { ("windows", 124), ("apple", 135) })
            {
                var face = Load(name);
                var style = new FontStyleDefinition { Font = name };
                using var font = new TrueTypeFont(100, 0, style, data, _ => face);
                if (font.MeasureTextWidth("AB") != horizontal || font.MeasureTextWidth("BA") != 130)
                    throw new Exception($"{name} horizontal kern must warm the same glyph pair in its own direction.");

                // Design-unit adjustments −1200 and +200. The equivalent GPOS
                // HarfBuzz reference matches both absolute positions and height.
                var upright = font.LayoutVerticalText(chain);
                Check(upright, [0, 20, 120, 180], [35, 61, 158]);
                if (font.MeasureVerticalText(chain).Y != 180 || font.MeasureVerticalText("二一").Y != 220 ||
                    font.MeasureTextWidth("AB") != horizontal)
                    throw new Exception($"{name} legacy kern must respect direction and pair order.");
                int[] pixels = Draw(upright);
                canvas.Clear(Color.Transparent);
                canvas.DrawText(font.LayoutVerticalText("一"), 12, 16);
                canvas.DrawText(font.LayoutVerticalText("二"), 12, 36);
                canvas.DrawText(font.LayoutVerticalText("三"), 12, 136);
                if (!pixels.Any(pixel => pixel != 0) || !pixels.SequenceEqual(driver.ReadArgb(surface)))
                    throw new Exception($"{name} legacy kern must match individually placed glyph pixels.");

                canvas.Clear(Color.Transparent);
                font.DrawVerticalString(canvas, chain, 12, 16, Color.White);
                if (!pixels.SequenceEqual(driver.ReadArgb(surface)))
                    throw new Exception($"{name} direct drawing must use the same vertical legacy kerning.");

                var fitted = font.LayoutVerticalText(pair, 100);
                Check(fitted, [0, 20, 100], [35, 61]);
                if (font.MeasureVerticalText(pair, 100).Y != 100)
                    throw new Exception($"{name} fitting must use the contracted pair even when its first glyph is taller than the column.");
                var wrapped = font.LayoutVerticalText(chain, 100);
                var upstream = wrapped.GetCaretPosition(new(2, TextAffinity.Upstream));
                var downstream = wrapped.GetCaretPosition(new(2));
                if (wrapped.Layers[0].Columns != 2 || wrapped.Height != 100 ||
                    upstream.Y != 100 || downstream.Y != 0 || upstream.X == downstream.X ||
                    !Draw(wrapped).SequenceEqual(Draw(font.LayoutVerticalText("一二\n三"))))
                    throw new Exception($"{name} column breaks must clear kerning with the following column.");

                var marked = font.LayoutVerticalText("一々二");
                Check(marked, [0, 20, 20, 100], [35, 10, 61]);
                pixels = Draw(marked);
                canvas.Clear(Color.Transparent);
                canvas.DrawText(font.LayoutVerticalText("一々"), 12, 16);
                canvas.DrawText(font.LayoutVerticalText("二"), 12, 36);
                if (!pixels.SequenceEqual(driver.ReadArgb(surface)))
                    throw new Exception($"{name} the legacy pair must leave an intervening mark attached to its base.");
                Check(font.LayoutVerticalText("一々々二", 100), [0, 20, 20, 20, 100], [35, 10, 10, 61]);

                var scoped = font.LayoutVerticalText(chain, [new("vkrn", 0, 1, 1)]);
                Check(scoped, [0, 140, 220, 280], [35, 181, 258]);
                using var disabled = new TrueTypeFont(100, 0, style, data, _ => face, features: new Dictionary<string, bool> { ["vkrn"] = false });
                Check(disabled.LayoutVerticalText(pair), [0, 140, 220], [35, 181]);
                var mixed = disabled.LayoutVerticalText("A" + pair, [new("vkrn", 1, 1, 2)]);
                if (mixed.Height != 160 || mixed.GetCaretPosition(new(2)).Y != 80 ||
                    !mixed.Layers[0].Glyphs[0].Clockwise)
                    throw new Exception($"{name} scoped vkrn must use source offsets after sideways text.");
                using var horizontalDisabled = new TrueTypeFont(100, 0, style, data, _ => face, features: new Dictionary<string, bool> { ["kern"] = false });
                Check(horizontalDisabled.LayoutVerticalText(pair), [0, 20, 100], [35, 61]);
                if (horizontalDisabled.MeasureTextWidth("AB") != 130)
                    throw new Exception($"{name} kern and vkrn must control their own directions.");
            }

            var gposFace = Load("gpos");
            using var gpos = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "gpos" }, data, _ => gposFace);
            Check(gpos.LayoutVerticalText(pair), [0, 80, 160], [35, 121]);
            Check(gpos.LayoutVerticalText(pair, [new("vkrn", 0, 1, 1)]), [0, 140, 220], [35, 181]);
            Check(gpos.LayoutVerticalText("二三"), [0, 80, 140], [41, 118]);
        }
        finally { canvas.PrepareForReuse(); }

        FontFace Load(string name)
        {
            using var source = archive.GetEntry(name + ".ttf").Open();
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            return data.Sources.LoadFace(bytes.ToArray());
        }

        int[] Draw(VerticalTextLayout layout)
        {
            canvas.Clear(Color.Transparent);
            canvas.DrawText(layout, 12, 16);
            return driver.ReadArgb(surface);
        }

        static void Check(VerticalTextLayout layout, int[] stops, int[] origins)
        {
            var glyphs = layout.Layers[0].Glyphs;
            if (layout.Layers[0].Columns != 1 || Math.Abs(layout.Height - stops[^1]) > .001f ||
                !glyphs.Select(glyph => (int)Math.Round(glyph.Y)).SequenceEqual(origins))
                throw new Exception($"Expected vertical kern height {stops[^1]} and glyphs at [{string.Join(", ", origins)}]. " +
                    $"Got {layout.Layers[0].Columns} columns, height {layout.Height} and glyphs at [{string.Join(", ", glyphs.Select(glyph => glyph.Y))}].");
            for (int i = 0; i < stops.Length; i++)
            {
                var position = layout.GetCaretPosition(new(i));
                bool distinct = (i == 0 || stops[i] != stops[i - 1]) && (i == stops.Length - 1 || stops[i] != stops[i + 1]);
                if (Math.Abs(position.Y - stops[i]) > .001f || distinct && layout.HitTestCaret(position.X, position.Y).Offset != i)
                    throw new Exception($"Expected vertical kern caret {i} at {stops[i]}, got {position}.");
                if (i + 1 < stops.Length && Math.Abs(layout.Selection(i, i + 1).Sum(rect => rect.Height) - (stops[i + 1] - stops[i])) > .001f)
                    throw new Exception($"Selection {i} must use the same vertical kern advance as the carets.");
            }
        }
    }

    public static void HangulSyllables()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("HarfBuzz-Hangul.zip");
        using var archive = new ZipArchive(file);
        void Check(string font, string input, int[] expected, int[] origins = null, int? advance = null)
        {
            using var inputFont = archive.GetEntry(font + ".ttf").Open();
            using var copy = new MemoryStream();
            inputFont.CopyTo(copy);
            var face = data.Sources.LoadFace(copy.ToArray());
            var layout = data.GetRun([face], 40, 0, false).Shape(input, 0, false);
            var actual = layout.Glyphs.Select(g => g.Entry.Metrics.GlyphId);
            if (!actual.SequenceEqual(expected)) throw new Exception($"Hangul {input}: expected [{string.Join(',', expected)}], got [{string.Join(',', actual)}].");
            float units = face.Tables["head"].U16(18) * FontCache.Resolution / 40;
            if (origins != null && (!layout.Glyphs.Select(g => (int)MathF.Round(g.X * units)).SequenceEqual(origins) ||
                (int)MathF.Round(layout.Width * units) != advance))
                throw new Exception($"Hangul tone {input}: origins [{string.Join(',', layout.Glyphs.Select(g => g.X * units))}], advance {layout.Width * units}.");
        }
        Check("Syllable", "\uac00\u11eb", [5, 6, 7]);
        Check("Syllable", "\u1100\u1161\u11eb", [5, 6, 7]);
        Check("Syllable", "\uac00", [1]);
        Check("Context", "\u1100\u1100", [6, 6]);
        Check("Context", "\uac00=>", [1, 9]);
        Check("Context", "\uac00\ub098", [8]);
        Check("Context", "\ub098\ub098", [11]);
        Check("Tone", "\uac00\u302e", [2, 5], [0, 200], 700);
        Check("Tone", "\uac00\u302f", [5, 3], [0, 50], 500);
        Check("Tone", "\u302e", [2, 4], [0, 200], 700);
        Check("Tone", "\u302f", [4, 3], [0, 50], 500);
        Check("Tone", "\u25cc\u302e", [2, 4], [0, 200], 700);
        Check("Tone", "\u25cc\u302f", [4, 3], [0, 50], 500);
        Check("Tone", "\u1100\u302e", [1, 2, 4], [0, 50, 500], 1000);
        Check("Tone", "\u1100\u302f", [1, 4, 3], [0, 500, 550], 1000);
    }

    public static void JoiningScripts() => CheckShaping("HarfBuzz-Joining.zip", 15);

    public static void MongolianForms() => CheckShaping("HarfBuzz-Mongolian.zip", 23);

    public static void SyriacForms() => CheckShaping("SyriacForms.zip", 21);

    public static void GujaratiUpstream() => CheckShaping("HarfBuzz-Gujarati.zip", 40, checkLtrCells: true);

    public static void GujaratiSyllables() => CheckShaping("Noto-Gujarati.zip", 45, checkLtrCells: true,
        pixelSample: ("NotoSansGujarati.ttf", "U+0A95,U+0ACD,U+0AB7,U+0ABF"));

    public static void MalayalamUpstream() => CheckShaping("HarfBuzz-Malayalam.zip", 32, checkLtrCells: true);

    public static void MalayalamSyllables() => CheckShaping("Noto-Malayalam.zip", 70, checkLtrCells: true,
        pixelSample: ("NotoSansMalayalam.ttf", "U+0D15,U+0D4A,U+0D1A,U+0D4D,U+0D1A,U+0D3F"));

    public static void TamilSyllables() => CheckShaping("HarfBuzz-Tamil.zip", 27, checkLtrCells: true);
    public static void KhmerSyllables() => CheckShaping("HarfBuzz-Khmer.zip", 135, checkLtrCells: true);
    public static void GurmukhiSyllables()
    {
        CheckShaping("HarfBuzz-Gurmukhi.zip", 26, checkLtrCells: true);
        CheckShaping("GurmukhiForms.zip", 10, checkLtrCells: true);
        CheckShaping("NotoGurmukhi.zip", 37, checkLtrCells: true,
            pixelSample: ("NotoSansGurmukhiFixture.ttf", "U+0A15,U+0A4D,U+0A30,U+0A3F,U+0A2A,U+0A3E"));
    }

    public static void OdiaSyllables()
    {
        CheckShaping("HarfBuzz-Odia.zip", 11, checkLtrCells: true);
        CheckShaping("NotoOdia.zip", 56, checkLtrCells: true,
            pixelSample: ("NotoSansOriyaFixture.ttf", "U+0B15,U+0B4B"));
    }

    public static void IndicScriptVersions() => CheckShaping("IndicScriptVersions.zip", 45, checkLtrCells: true);
    public static void TeluguSyllables() => CheckShaping("HarfBuzz-Telugu.zip", 62, checkLtrCells: true,
        pixelSample: ("NotoTeluguFixture.ttf", "U+0C15,U+0C4D,U+0C24,U+0C4D,U+0C30"));
    public static void SinhalaSyllables() => CheckShaping("HarfBuzz-Sinhala.zip", 97, checkLtrCells: true,
        pixelSample: ("NotoSansSinhala-Regular.ttf", "U+0D9A,U+0DDC"));

    public static void JavaneseSyllables() => CheckShaping("NotoJavanese.zip", 40, checkLtrCells: true,
        pixelSample: ("NotoSansJavanese-Regular.ttf", "U+A98F,U+A9C0,U+A9B2,U+A9B6"));

    public static void BalineseSyllables() => CheckShaping("NotoBalinese.zip", 61, checkLtrCells: true,
        pixelSample: ("NotoSansBalinese-Regular.ttf", "U+1B13,U+1B44,U+1B16,U+1B40,U+1B02"));

    public static void SundaneseSyllables() => CheckShaping("NotoSundanese.zip", 431, checkLtrCells: true,
        pixelSample: ("NotoSansSundanese-Regular.ttf", "U+1B8A,U+1BA2,U+1BA3,U+1BA6,U+1B81"));

    public static void TibetanSyllables() => CheckShaping("NotoTibetan.zip", 1089, checkLtrCells: true,
        pixelSample: ("NotoSerifTibetan-Regular.ttf", "U+0F62,U+0F90,U+0FB1,U+0F71,U+0F72,U+0F7E"));

    public static void GranthaSyllables() => CheckShaping("NotoGrantha.zip", 1301, checkLtrCells: true,
        pixelSample: ("NotoSansGrantha-Regular.ttf", "U+11330,U+1134D,U+11315,U+1134B"));

    public static void ChakmaSyllables() => CheckShaping("NotoChakma.zip", 1203, checkLtrCells: true,
        pixelSample: ("NotoSansChakma-Regular.ttf", "U+11120,U+11133,U+1111A,U+1112C"));

    public static void TaiThamSyllables() => CheckShaping("NotoTaiTham.zip", 1435, checkLtrCells: true,
        pixelSample: ("NotoSansTaiTham-Regular.ttf", "U+1A20,U+1A6E,U+1A75,U+1A60,U+1A20"));

    public static void TaiThamUseSyllables()
    {
        CheckShaping("PayapLanna.zip", 1437, checkLtrCells: true,
            pixelSample: ("PayapLanna-Regular.ttf", "U+1A20,U+1A56,U+1A6E,U+1A75"));
        CheckShaping("Lamphun.zip", 1447, checkLtrCells: true,
            pixelSample: ("Lamphun.otf", "U+1A20,U+1A60,U+1A36,U+1A6E"));
    }

    public static void KannadaSyllables()
    {
        CheckShaping("HarfBuzz-Kannada.zip", 18, checkLtrCells: true);
        CheckShaping("NotoKannada.zip", 177, checkLtrCells: true,
            pixelSample: ("NotoSansKannadaFixture.ttf", "U+0CB0,U+0CCD,U+0C95,U+0CCD,U+0CB7,U+0CCB,U+0C82"));
    }

    public static void InvalidIndicVowels()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var archive = new ZipArchive(FontFixture.Open("IndicVowelConstraints.zip"));
        using var stream = archive.GetEntry("ConstraintFixture.ttf").Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var face = data.Sources.LoadFace(bytes.ToArray());
        var run = data.GetRun([face], 64, 0, false);
        using var font = new TrueTypeFont(32, 0, new FontStyleDefinition { Font = "constraint" }, data, _ => face);
        using var records = new StreamReader(archive.GetEntry("IndicShapingInvalidCluster.txt").Open());
        int count = 0;
        while (records.ReadLine() is { } line)
        {
            if (line.TrimStart().StartsWith('#') || string.IsNullOrWhiteSpace(line)) continue;
            var values = line.Split(';')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(n => int.Parse(n, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
            int split = values.Length == 3 && values[0] == 0x0930 ? 2 : 1;
            string before = string.Concat(values[..split].Select(char.ConvertFromUtf32));
            string after = string.Concat(values[split..].Select(char.ConvertFromUtf32));
            foreach (string transparent in new[] { "", "\u200d\u034f" })
            {
                string input = before + transparent + after, explicitCircle = before + transparent + "\u25cc" + after;
                var state = new IndicVowelConstraints();
                string expanded = string.Concat(input.EnumerateRunes().Select(r => state.Expand(r.ToString(), [r.Value])));
                if (expanded != explicitCircle) throw new Exception($"Wrong constraint break in {line}");
                var layout = run.Shape(input, 0, false);
                if (!layout.Glyphs.Any(g => g.Entry.Metrics.GlyphId == face.FindGlyph(0x25cc)))
                    throw new Exception($"Missing dotted circle for {line}");
                // Explicitly inserting a circle in this triple exposes a second listed
                // pair to preprocessing. The original input consumes its first pair once.
                if (!(values.Length == 3 && values[0] == 0x11200))
                {
                    var expected = run.Shape(explicitCircle, 0, false);
                    static (GlyphKey, float, float) Ink(GlyphPosition g) => (g.Entry.Key, g.X, g.Y);
                    if (!layout.Glyphs.Select(Ink).SequenceEqual(expected.Glyphs.Select(Ink)))
                        throw new Exception($"Implicit and explicit circle glyphs differ for {line}");
                }
                var paragraph = font.LayoutText(input);
                var stops = UnicodeBreaks.Starts(input).Append(input.Length).ToHashSet();
                if (Math.Abs(font.MeasureTextWidth(input) - layout.Width) > .01f ||
                    Math.Abs(paragraph.Selection(0, input.Length).Sum(r => r.Width) - layout.Width) > .01f ||
                    Enumerable.Range(0, (int)Math.Ceiling(layout.Width) + 1).Any(x => !stops.Contains(paragraph.HitTestCaret(x, 0).Offset)))
                    throw new Exception($"Inserted circle changed the source editing stops for {line}");
            }
            count++;
        }
        if (count != 103) throw new Exception($"Read {count} invalid-cluster rules.");
        foreach (string input in new[] { "कि", "अअ", "अ अ", "अ\u25ccा", "अ\tा", "अ\nा" })
        {
            var state = new IndicVowelConstraints();
            if (state.Expand(input, input.EnumerateRunes().Select(r => r.Value).ToArray()) != input)
                throw new Exception($"Unexpected dotted circle in {input}");
        }
        using var missingCircleStream = archive.GetEntry("MissingCircle.ttf").Open();
        using var missingCircleBytes = new MemoryStream();
        missingCircleStream.CopyTo(missingCircleBytes);
        var missingCircleFace = data.Sources.LoadFace(missingCircleBytes.ToArray());
        var missingCircleRun = data.GetRun([missingCircleFace], 64, 0, false);
        int[] Glyphs(string text) => missingCircleRun.Shape(text, 0, false).Glyphs.Select(g => g.Entry.Metrics.GlyphId).ToArray();
        int baseGlyph = missingCircleFace.FindGlyph(0x0c12), markGlyph = missingCircleFace.FindGlyph(0x0c55);
        int question = missingCircleFace.FindGlyph('?');
        if (question == 0 || baseGlyph == 0 || markGlyph == 0 || missingCircleFace.FindGlyph(0x25cc) != 0 ||
            !Glyphs("\u0c12\u0c55").SequenceEqual([baseGlyph, 0, markGlyph]) ||
            !Glyphs("\u25cc").SequenceEqual([question]))
            throw new Exception("Missing synthetic circle did not retain its face's missing glyph.");
    }

    private static void CheckShaping(string fixture, int expectedCount, bool checkLtrCells = false,
        (string Face, string Scalars)? pixelSample = null)
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open(fixture);
        using var archive = new ZipArchive(file);
        using var reader = new StreamReader(archive.GetEntry("cases.txt").Open());
        var faces = new Dictionary<string, FontFace>();
        const float size = 32f;
        int count = 0, pixelChecks = 0;
        var errors = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(';');
            if (!faces.TryGetValue(fields[1], out var face))
            {
                using var input = archive.GetEntry(fields[1]).Open();
                using var copy = new MemoryStream();
                input.CopyTo(copy);
                faces.Add(fields[1], face = data.Sources.LoadFace(copy.ToArray()));
            }
            var text = string.Concat(Scalars(fields[2]).Select(char.ConvertFromUtf32));
            float units = face.Tables["head"].U16(18) / size;
            var style = new FontStyleDefinition { Font = fields[1] };
            if (fields.Length > 7 && fields[7].Length != 0) style.Features = new() { [fields[7]] = true };
            var settings = FontFeatureSettings.Create(style.Features, null);
            var layout = data.GetRun([face], size * FontCache.Resolution, 0, false, features: settings).Shape(text, 0, false);
            var glyphs = layout.Glyphs;
            string Result(Func<GlyphPosition, int> value) => string.Join(',', glyphs.Select(value));
            int expectedAdvance = int.Parse(fields[6], CultureInfo.InvariantCulture);
            if (Result(g => g.Entry.Metrics.GlyphId) != fields[3] ||
                Result(g => (int)MathF.Round(g.X * units)) != fields[4] || Result(g => (int)MathF.Round(g.Y * units)) != fields[5] ||
                (int)MathF.Round(layout.Width * units) != expectedAdvance)
                errors.Add($"{fields[0]} {fields[2]}: expected glyphs/x/y {fields[3]}/{fields[4]}/{fields[5]}, got {Result(g => g.Entry.Metrics.GlyphId)}/{Result(g => (int)MathF.Round(g.X * units))}/{Result(g => (int)MathF.Round(g.Y * units))}.");
            using var font = new TrueTypeFont(size, 0, style, data, _ => face);
            var paragraph = font.LayoutText(text);
            if (pixelSample == (fields[1], fields[2]))
            {
                CheckShapingPixels(driver, app, data, face, font, paragraph, text, size, units, fields);
                pixelChecks++;
            }
            float expected = expectedAdvance / units;
            double selection = paragraph.Selection(0, text.Length).Sum(rect => rect.Width);
            float caretSpan = Math.Abs(paragraph.GetCaretPosition(new(text.Length)).X - paragraph.GetCaretPosition(new(0)).X);
            if (Math.Abs(paragraph.Width - expected) > .02f || Math.Abs(font.MeasureTextWidth(text) - expected) > .02f ||
                Math.Abs(selection - expected) > .02f || Math.Abs(caretSpan - expected) > .02f)
                errors.Add($"{fields[0]} {fields[2]}: expected {expected}, layout {paragraph.Width}, selection {selection}, carets {caretSpan}.");
            if (fields.Length > 8)
            {
                string carets = string.Join(',', UnicodeBreaks.Starts(text).Append(text.Length)
                    .Select(index => (int)MathF.Round(paragraph.GetCaretPosition(new(index)).X * units)));
                if (carets != fields[8])
                    errors.Add($"{fields[0]} {fields[2]}: expected caret positions {fields[8]}, got {carets}.");
            }
            if (checkLtrCells)
                foreach (var (start, length) in UnicodeBreaks.Elements(text))
                {
                    int end = start + length;
                    float left = paragraph.GetCaretPosition(new(start)).X, right = paragraph.GetCaretPosition(new(end)).X;
                    double selected = paragraph.Selection(start, end).Sum(rect => rect.Width);
                    if (right < left || Math.Abs(selected - (right - left)) > .02f || right - left > .02f &&
                        (paragraph.HitTestCaret(left + (right - left) * .25f, 0).Offset != start ||
                         paragraph.HitTestCaret(left + (right - left) * .75f, 0).Offset != end))
                        errors.Add($"{fields[0]} {fields[2]}: grapheme {start}..{end} has caret interval {left}..{right} and selection {selected}.");
                }
            count++;
        }
        if (errors.Count != 0) throw new Exception(string.Join(Environment.NewLine, errors));
        if (count != expectedCount) throw new Exception($"{fixture}: read {count} shaping samples of {expectedCount}.");
        if (pixelSample.HasValue && pixelChecks != 1)
            throw new Exception($"{fixture}: matched {pixelChecks} rows for the rendered pixel sample {pixelSample}.");
    }

    private static void CheckShapingPixels(IGraphicsDriver driver, TestApp app, FontCache data,
        FontFace face, TrueTypeFont font, TextLayout paragraph, string text, float size, float units, string[] fields)
    {
        const int left = 16, baseline = 56;
        using var surface = driver.CreateRenderTarget(160, 96);
        var canvas = surface.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        canvas.LinearBlend = true;
        canvas.Clear(Color.Transparent);

        // Use the same outline masks in both drawings. HarfBuzz supplies the glyph IDs and baseline-relative positions
        // in design units, and the ordinary image blitter paints them without going through text drawing.
        static int[] Parse(string values) => values.Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        int[] ids = Parse(fields[3]), xs = Parse(fields[4]), ys = Parse(fields[5]);
        float rasterScale = 1 / FontCache.Resolution;
        var scale = Transform2D.CreateScale(rasterScale);
        string sample = $"{fields[1]} {fields[0]} ({fields[2]})";
        for (int i = 0; i < ids.Length; i++)
        {
            var index = data.Metrics.Get(face, ids[i], size * FontCache.Resolution);
            if (index.Metrics is not { Width: > 0, Height: > 0, Bitmap.Exists: false, HasColor: false })
                throw new Exception($"{sample}: expected a nonempty monochrome outline for glyph {ids[i]}.");

            var glyph = data.Atlas.GetGlyph(index, 0, smoothing: true, blackOutline: false);
            float x = left + xs[i] / units + (glyph.X + glyph.Source.Width / 2f) * rasterScale;
            float y = baseline + ys[i] / units + (glyph.Y + glyph.Source.Height / 2f) * rasterScale;
            canvas.DrawImageMatrix(glyph.Image, ref scale, glyph.Source, x, y);
        }

        int[] expected = driver.ReadArgb(surface);
        if (!expected.Any(pixel => pixel != 0))
            throw new Exception($"{sample}: the positioned outlines produced no ink.");

        canvas.Clear(Color.Transparent);
        canvas.SetFont(font);
        canvas.DrawString(text, left, baseline);
        CheckPixels("immediate");

        canvas.Clear(Color.Transparent);
        canvas.DrawText(paragraph, left, baseline - face.GetAscent(size));
        CheckPixels("retained");

        void CheckPixels(string drawing)
        {
            var readback = driver.ReadArgb(surface);
            for (int i = 0; i < expected.Length; i++)
                if (readback[i] != expected[i])
                    throw new Exception($"{sample}: {drawing} drawing differs from HarfBuzz-positioned outlines at " +
                        $"({i % surface.Width}, {i / surface.Width}): expected {expected[i]:X8}, got {readback[i]:X8}.");
        }
    }

    public static void VariableLayout()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var reference = app.Resources.Get<FontAsset>(new ResourceId("variation", "VariableLayout"));
        foreach (var (weight, single, pair) in new[] { (400, 40, 79), (649, 40, 79), (650, 70, 130), (900, 70, 130) })
        {
            using var font = app.Fonts.Create(reference, new FontFaceRequest(weight), 100);
            if (Math.Abs(font.MeasureTextWidth("A") - single) > .01f || Math.Abs(font.LayoutText("AA").Width - pair) > .01f)
                throw new Exception($"Variation layout at wght={weight}: expected {single}/{pair}, got {font.MeasureTextWidth("A")}/{font.LayoutText("AA").Width}.");
        }
    }

    public static void VariableKerning()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var reference = app.Resources.Get<FontAsset>(new ResourceId("variation", "Roboto"));
        foreach (var (weight, expected) in new[] { (400, -99), (900, -208) })
        {
            using var font = app.Fonts.Create(reference, new FontFaceRequest(weight), 64);
            var pair = font.LayoutText("To");
            float advance = pair.Width - font.MeasureTextWidth("T") - font.MeasureTextWidth("o");
            if (Math.Abs(advance - expected * 64f / 2048) > .01f)
                throw new Exception($"Roboto To kerning at weight {weight}: {advance}, expected {expected} design units.");
        }
    }

    public static void CoupledAxes()
    {
        using var file = FontFixture.Open("HarfBuzz-Avar2.ttf");
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        var font = new FontAsset(copy.ToArray());
        // Bounds and advances from the independent FontTools glyph set at these design coordinates.
        foreach (var (weight, width, left, advance) in new[] { (900, 100, 308, 648), (400, 200, 79, 600), (900, 200, 193, 641) })
        {
            var bytes = FontVariations.Instantiate(font, new Dictionary<string, float> { ["wght"] = weight, ["wdth"] = width }, out _, out _);
            using var face = new FontFace(bytes);
            var glyph = face.GetMetrics(face.FindGlyph('A'), 1000);
            if (glyph.X != left || Math.Abs(glyph.Advance - advance) > .1f)
                throw new Exception($"avar 2 at {weight}/{width}: x={glyph.X}, advance={glyph.Advance}, expected {left}/{advance}.");
        }
    }

    public static void BitmapStrikes()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("SbixFixture.ttf");
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        var face = data.Sources.LoadResidentFace(copy.ToArray());
        GlyphMetrics At(char c, float size) => face.GetMetrics(face.FindGlyph(c), size);
        var tall = At('a', 16);
        var wide = At('b', 4);
        var duplicate = At('c', 4);
        if (tall is not { Width: 8, Height: 16, Y: -16, Bitmap.PpemY: 16 } ||
            wide is not { X: 1, Y: -1, Width: 4, Height: 2 } ||
            duplicate is not { X: -1, Y: -3, Width: 4, Height: 2 } ||
            !duplicate.Bitmap.ImageBytes.Span.SequenceEqual(wide.Bitmap.ImageBytes.Span) ||
            At('b', 16).Bitmap.PpemY != 4 || At('d', 16) is not { Width: > 0, Bitmap.Exists: false })
            throw new Exception("sbix strike selection, bearings, duplicate bitmap or outline fallback.");
        using var font = new TrueTypeFont(16, 0, new FontStyleDefinition { Font = "Sbix" }, data, _ => face);
        using var screen = driver.CreateRenderTarget(128, 64);
        var canvas = screen.GetGraphics(app.Render);
        var layout = font.LayoutText("abcde");
        canvas.SetFont(font); canvas.SetColor(Color.White); canvas.Clear(Color.Transparent);
        canvas.DrawText(layout, 4, 16);
        bool Channel(int shift) => driver.ReadArgb(screen).Any(p => ((uint)p >> 24) > 220 && ((p >> shift) & 255) > 220 &&
            ((p >> ((shift + 8) % 24)) & 255) < 50 && ((p >> ((shift + 16) % 24)) & 255) < 50);
        if (layout.Width != 80 || !Channel(16) || !Channel(0) || !Channel(8))
            throw new Exception("sbix layout and pixel readback must include the red and blue PNGs and the green JPEG.");
        var records = face.Tables.Records.ToDictionary();
        uint sbix = OpenTypeTables.Tag("sbix");
        byte[] both = records[sbix].Bytes.ToArray();
        both[3] |= 2;
        records[sbix] = new(both);
        var layeredFace = data.Sources.LoadFace(FontVariations.PackTables(records, 0x00010000));
        using var layered = new TrueTypeFont(16, 0, new FontStyleDefinition { Font = "Sbix" }, data, _ => layeredFace);
        int[] Draw(TrueTypeFont selected)
        {
            canvas.SetFont(selected);
            canvas.SetColor(new Color(0, 255, 0));
            canvas.Clear(Color.Transparent);
            var retained = selected.LayoutText("a");
            if (retained.Width != 16) throw new Exception("The sbix foreground outline must share the bitmap advance.");
            canvas.DrawText(retained, 4, 16);
            return driver.ReadArgb(screen);
        }
        var basePixels = Draw(font);
        var overlaid = Draw(layered);
        if (!overlaid.Where((p, i) => p == unchecked((int)0xff00ff00) && (uint)basePixels[i] >> 24 > 240).Any() ||
            !overlaid.Where((p, i) => p == basePixels[i] && (uint)p >> 24 > 240 && p != unchecked((int)0xff00ff00)).Any())
            throw new Exception("The foreground outline must cover part of the bitmap when the sbix draw-outlines flag is set.");

        // Retain a valid PNG header and break only the IDAT zlib stream.
        var corrupt = tall.Bitmap.ImageBytes.ToArray();
        int compressed = corrupt.AsSpan().IndexOf("IDAT"u8) + 4;
        if (compressed < 37) throw new Exception("Expected a complete PNG header followed by IDAT.");
        corrupt.AsSpan(compressed, 2).Clear();
        var damagedTable = face.Tables["sbix"].Bytes.ToArray();
        int imageOffset = damagedTable.AsSpan().IndexOf(tall.Bitmap.ImageBytes.Span);
        corrupt.CopyTo(damagedTable, imageOffset);
        records[sbix] = new(damagedTable);
        var damagedSbix = data.Sources.LoadFace(FontVariations.PackTables(records, 0x00010000));
        int tallGlyph = damagedSbix.FindGlyph('a');
        if (damagedSbix.GetMetrics(tallGlyph, 16).Bitmap.PpemY != 4)
            throw new Exception("A damaged nearest sbix strike must leave the next valid size available.");
        var smallImage = At('a', 4).Bitmap.ImageBytes.Span;
        int smallOffset = damagedTable.AsSpan().IndexOf(smallImage);
        int smallCompressed = smallImage.IndexOf("IDAT"u8) + 4;
        if (smallOffset < 0 || smallCompressed < 37) throw new Exception("Expected a valid PNG at the smaller size.");
        damagedTable.AsSpan(smallOffset + smallCompressed, 2).Clear();
        damagedSbix = data.Sources.LoadFace(FontVariations.PackTables(records, 0x00010000));
        records.Remove(sbix);
        var outlineFace = data.Sources.LoadFace(FontVariations.PackTables(records, 0x00010000));
        CheckDamagedImage(damagedSbix, 'a');

        int colorGlyph = outlineFace.FindGlyph('a');
        var index = new byte[80];
        var image = new byte[13 + corrupt.Length];
        Write32(index, 0, 0x00030000);
        Write32(index, 4, 1);
        Write32(index, 8, 56);
        Write32(index, 12, 24);
        Write32(index, 16, 1);
        Write16(index, 48, colorGlyph);
        Write16(index, 50, colorGlyph);
        index[52] = index[53] = 16;
        index[54] = 32;
        index[55] = 1;
        Write16(index, 56, colorGlyph);
        Write16(index, 58, colorGlyph);
        Write32(index, 60, 8);
        Write16(index, 64, 1);
        Write16(index, 66, 17);
        Write32(index, 68, 4);
        Write32(index, 76, image.Length - 4);
        Write32(image, 0, 0x00030000);
        image[4] = (byte)tall.Bitmap.Height;
        image[5] = (byte)tall.Bitmap.Width;
        image[7] = (byte)tall.Bitmap.Height;
        image[8] = 16;
        Write32(image, 9, corrupt.Length);
        records[OpenTypeTables.Tag("CBLC")] = new(index);
        records[OpenTypeTables.Tag("CBDT")] = new(image);
        tall.Bitmap.ImageBytes.Span.CopyTo(image.AsSpan(13));
        var healthyCbdt = data.Sources.LoadFace(FontVariations.PackTables(records, 0x00010000));
        if (!healthyCbdt.HasColor(colorGlyph, 16)) throw new Exception("The synthetic CBDT strike must work before damage.");
        corrupt.CopyTo(image, 13);
        CheckDamagedImage(data.Sources.LoadFace(FontVariations.PackTables(records, 0x00010000)), 'a');
        canvas.PrepareForReuse();

        void CheckDamagedImage(FontFace damaged, char scalar)
        {
            int glyph = damaged.FindGlyph(scalar);
            var ink = damaged.GetMetrics(glyph, 16);
            bool hasColor = damaged.HasColor(glyph, 16);
            if (!damaged.HasOutline(glyph) || hasColor || ink is not { Width: > 0, Bitmap.Exists: false })
                throw new Exception($"Corrupt image must be excluded before selecting color or measuring ink. Outline={damaged.HasOutline(glyph)}, color={hasColor}, strike={ink.Bitmap.PpemY}.");
            using var fallback = new TrueTypeFont(16, 0, new FontStyleDefinition { Font = "Damaged" }, data, _ => damaged);
            using var outline = new TrueTypeFont(16, 0, new FontStyleDefinition { Font = "Outline" }, data, _ => outlineFace);
            var actual = Draw(fallback);
            if (!actual.Any(pixel => pixel != 0) || !actual.SequenceEqual(Draw(outline)) ||
                fallback.GetRenderBounds("a") != outline.GetRenderBounds("a") ||
                fallback.LayoutText("a").Selection(0, 1).Single() != outline.LayoutText("a").Selection(0, 1).Single())
                throw new Exception("Fallback to the glyph outline must preserve pixels, bounds and selection geometry.");
        }

        static void Write16(byte[] target, int offset, int value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(target.AsSpan(offset), checked((ushort)value));
        static void Write32(byte[] target, int offset, int value) => System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(target.AsSpan(offset), value);
    }

    public static void TiffStrikes() => CompareTiffStrikes("TiffStrikes.zip");

    public static void TiffFaxStrikes() => CompareTiffStrikes("TiffFaxStrikes.zip");

    private static void CompareTiffStrikes(string fixture)
    {
        using var file = FontFixture.Open(fixture);
        using var archive = new ZipArchive(file);
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        FontFace Face(string name)
        {
            using var source = archive.GetEntry(name).Open();
            using var copy = new MemoryStream();
            source.CopyTo(copy);
            return data.Sources.LoadFace(copy.ToArray());
        }
        var tiff = Face("tiff.ttf");
        var png = Face("png.ttf");
        using var screen = driver.CreateRenderTarget(1024, 112);
        var canvas = screen.GetGraphics(app.Render);
        canvas.SetColor(Color.White);
        using var cases = new StreamReader(archive.GetEntry("cases.txt").Open());
        while (cases.ReadLine() is { } description)
        {
            char c = description[0];
            string text = c.ToString();
            var reference = png.GetMetrics(png.FindGlyph(c), 64).Bitmap;
            var bitmap = tiff.GetMetrics(tiff.FindGlyph(c), 64).Bitmap;
            if (description[1] == '!')
            {
                if (bitmap.Exists || reference.Exists)
                    throw new Exception($"Expected an outline for {description}.");
            }
            else
            {
                if (bitmap.Tiff == null || bitmap.Width != reference.Width || bitmap.Height != reference.Height)
                    throw new Exception($"TIFF strike dimensions for {description}.");
                byte[] rgba = new byte[4 * bitmap.Width * bitmap.Height];
                reference.Paint(rgba, bitmap.Width, bitmap.Height, 0, false);
                if (!rgba.AsSpan().SequenceEqual(bitmap.Tiff.Decode())) throw new Exception($"TIFF decoded pixels for {description}.");
            }
            // At 5 ppem the 5301x5 fax strip is only 0.39 pixels high and may miss
            // every sample. At 12 ppem it needs a wider 2x atlas page but fits the target.
            float size = reference.Width > 1024 ? 12 : 32;
            using var actual = new TrueTypeFont(size, 0, new FontStyleDefinition { Font = "TIFF" }, data, _ => tiff);
            using var expected = new TrueTypeFont(size, 0, new FontStyleDefinition { Font = "PNG" }, data, _ => png);
            var actualLayout = actual.LayoutText(text);
            var expectedLayout = expected.LayoutText(text);
            var bounds = actual.GetRenderBounds(text);
            if (actualLayout.Width != expectedLayout.Width || actualLayout.Height != expectedLayout.Height ||
                bounds.IsEmpty() || bounds != expected.GetRenderBounds(text))
                throw new Exception($"TIFF layout advance or ink bounds for {description}.");
            int[] Draw(TrueTypeFont font, TextLayout layout)
            {
                canvas.SetFont(font); canvas.Clear(Color.Transparent);
                canvas.DrawText(layout, 6, 24);
                return driver.ReadArgb(screen);
            }
            var pixels = Draw(actual, actualLayout);
            if (!pixels.Any(p => p != 0) || !pixels.SequenceEqual(Draw(expected, expectedLayout)))
                throw new Exception($"TIFF retained atlas rendering for {description}.");
            if (description != "B packbits") continue;

            // The fixture stores a single strip immediately after the classic TIFF header.
            var tables = tiff.Tables.Records.ToDictionary();
            uint sbix = OpenTypeTables.Tag("sbix");
            var table = tables[sbix].Bytes.ToArray();
            int imageOffset = table.AsSpan().IndexOf(bitmap.ImageBytes.Span);
            int directory = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bitmap.ImageBytes.Span[4..]);
            table.AsSpan(imageOffset + 8, directory - 8).Fill(128); // PackBits no-ops cannot produce any samples.
            tables[sbix] = new(table);
            var broken = data.Sources.LoadFace(FontVariations.PackTables(tables, 0x00010000));
            tables.Remove(sbix);
            var outline = data.Sources.LoadFace(FontVariations.PackTables(tables, 0x00010000));
            using var brokenFont = new TrueTypeFont(size, 0, new FontStyleDefinition { Font = "Broken" }, data, _ => broken);
            using var outlineFont = new TrueTypeFont(size, 0, new FontStyleDefinition { Font = "Outline" }, data, _ => outline);
            int glyph = broken.FindGlyph(c);
            if (broken.HasColor(glyph, size) || brokenFont.GetRenderBounds(text) != outlineFont.GetRenderBounds(text) ||
                !Draw(brokenFont, brokenFont.LayoutText(text)).SequenceEqual(Draw(outlineFont, outlineFont.LayoutText(text))))
                throw new Exception("A TIFF with a complete directory and damaged PackBits samples must draw its outline.");
        }
        canvas.PrepareForReuse();
    }

    public static void SvgGlyphs()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var reference = app.Resources.Get<FontAsset>(new ResourceId("variation", "Svg"));
        using var lease = reference.Load();
        using var face = new FontFace(lease.Value.Bytes.Span);
        SvgPathCommands(face);
        SvgClipBoundaries(face);
        var a = face.GetMetrics(face.FindGlyph('A'), 100);
        var b = face.GetMetrics(face.FindGlyph('B'), 100);
        if (a is not { X: 5, Y: -70, Width: 40, Height: 40, Paint.UsesForeground: true } ||
            b is not { X: 20, Y: -75, Width: 40, Height: 70, Paint.UsesForeground: false } ||
            face.GetMetrics(face.FindGlyph('D'), 100) is not { Paint: null, Width: > 0 })
            throw new Exception($"OpenType SVG ink bounds or outline fallback: A={a.X},{a.Y} {a.Width}x{a.Height}, B={b.X},{b.Y} {b.Width}x{b.Height}.");
        using var font = app.Fonts.Create(reference, 50);
        using var screen = driver.CreateRenderTarget(100, 100);
        var canvas = screen.GetGraphics(app.Render);
        canvas.SetFont(font);
        int[] Draw(string text, Color color)
        {
            canvas.Clear(Color.Transparent); canvas.SetColor(color); canvas.DrawText(font.LayoutText(text), 4, 4);
            return driver.ReadArgb(screen);
        }
        var green = new Color(0, 255, 0);
        var first = Draw("A", green);
        var blue = Draw("B", green);
        if (font.LayoutText("ABC").Width != 80 || !first.SequenceEqual(Draw("C", green)) ||
            !first.SequenceEqual(Draw("☺️", green)) || !first.Contains(unchecked((int)0xff00ff00)) ||
            !first.Contains(unchecked((int)0xffff0000)) || first.SequenceEqual(Draw("A", Color.White)) ||
            !blue.Any(p => (uint)p >> 24 is >= 126 and <= 129 && (p & 255) > 100) || blue.Any(p => (uint)p >> 24 > 129) ||
            Draw("☺︎", Color.White).Any(p => (p & 255) != (p >> 16 & 255)))
            throw new Exception("SVG group/use, gzip viewBox, currentColor, or monochrome presentation.");
        canvas.PrepareForReuse();
    }

    private static void SvgPathCommands(FontFace face)
    {
        byte[] Pixels(string d, string rule = "nonzero")
        {
            var element = new System.Xml.Linq.XElement("path", new System.Xml.Linq.XAttribute("d", d),
                new System.Xml.Linq.XAttribute("fill-rule", rule));
            var root = new System.Xml.Linq.XElement("svg", element);
            var paint = SvgGlyphPaint.Create(root, element, [], 100);
            var glyph = paint.Metrics(face, 1, 100, 1);
            byte[] result = new byte[4 * glyph.Width * glyph.Height];
            paint.Render(glyph, result, 0, Color.White);
            return result;
        }
        const string ring = "M10 10H90V90H10ZM30 30h40v40h-40z";
        int center = 4 * (40 * 80 + 40) + 3;
        if (Pixels(ring)[center] != 255 || Pixels(ring, "evenodd")[center] != 0)
            throw new Exception("SVG subpath winding and even-odd fill rule.");
        var explicitCurve = Pixels("M10 50 C20 10 30 10 40 50 C50 90 60 90 70 50 Q80 30 90 50 Q100 70 110 50 Z");
        var compactCurve = Pixels("m1e1 50c10-40 20-40 30 0s20 40 30 0q10-20 20 0t20 0z");
        if (!explicitCurve.Any(v => v != 0) || !explicitCurve.SequenceEqual(compactCurve))
            throw new Exception("Relative and reflected cubic and quadratic SVG controls.");
    }

    private static void SvgClipBoundaries(FontFace face)
    {
        SvgGlyphPaint Parse(string contents)
        {
            var root = System.Xml.Linq.XElement.Parse("<svg>" + contents + "</svg>");
            var ids = root.Descendants().Where(e => e.Attribute("id") != null).ToDictionary(e => (string)e.Attribute("id"));
            return SvgGlyphPaint.Create(root, ids["glyph1"], ids, 1000);
        }
        const string rectangle = "<rect id='glyph1' width='60' height='40' clip-path='url(#edge)'/>";
        foreach (string shape in new[] { "", "<rect x='100' width='8' height='20'/>", "<rect width='30' height='10' visibility='hidden'/>" })
        {
            var paint = Parse("<defs><clipPath id='edge'>" + shape + "</clipPath></defs>" + rectangle);
            var metrics = paint.Metrics(face, 1, 100, .1f);
            if (metrics.Width != 0 || metrics.Height != 0 || metrics.Advance <= 0)
                throw new Exception("An empty or disjoint SVG clip changed the advance or retained pixels.");
        }
        if (Parse("<defs><clipPath id='edge' clip-path='url(#edge)'><circle r='5'/></clipPath></defs>" + rectangle) != null)
            throw new Exception("A recursive SVG clip should use the font outline fallback.");
        const string line = "<line id='glyph1' x1='10' x2='90' y1='35' y2='35' stroke='currentColor' stroke-width='10' clip-path='url(#edge)'/>";
        var clipped = Parse("<defs><clipPath id='edge'><rect x='35' width='20' height='80'/></clipPath></defs>" + line);
        var cropped = clipped.Metrics(face, 1, 1000, 1);
        if (!clipped.UsesForeground || cropped is not { X: 35, Y: 30, Width: 20, Height: 10 })
            throw new Exception("User-space clipping lost the stroke of a horizontal SVG line.");
        var pixels = new byte[cropped.Width * cropped.Height * 4];
        clipped.Render(cropped, pixels, 0, new Color(0x30, 0x60, 0x90));
        if (!pixels.AsSpan(0, 4).SequenceEqual(new byte[] { 0x30, 0x60, 0x90, 255 }))
            throw new Exception("A clipped SVG stroke lost its foreground tint.");
        var degenerate = Parse("<defs><clipPath id='edge' clipPathUnits='objectBoundingBox'><rect width='1' height='1'/></clipPath></defs>" + line);
        if (degenerate.Metrics(face, 1, 1000, 1).Height != 0)
            throw new Exception("A stroked line with a degenerate object bounding box acquired an object-relative clip.");
    }

    public static void SvgPaths()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("SvgSmileys.zip");
        using var archive = new ZipArchive(file);
        TrueTypeFont FontFrom(string fileName)
        {
            using var stream = archive.GetEntry(fileName).Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var face = data.Sources.LoadFace(bytes.ToArray());
            return new TrueTypeFont(48, 0, new FontStyleDefinition { Font = fileName }, data, _ => face);
        }
        using var svg = FontFrom("twemoji_smiley-picosvgz.ttf");
        using var colr = FontFrom("twemoji_smiley-glyf_colr_1.ttf");
        using var screen = driver.CreateRenderTarget(90, 90);
        var g = screen.GetGraphics(app.Render);
        g.SetColor(Color.White);
        foreach (int scalar in new[] { 0x263a, 0x1f601, 0x1f603, 0x1f604, 0x1f605, 0x1f606, 0x1f607, 0x1f608, 0x1f60a, 0x1f60d, 0x1f60e, 0x1f60f, 0x1f619, 0x1f642, 0x1f970 })
        {
            string text = char.ConvertFromUtf32(scalar);
            int[] Draw(TrueTypeFont font)
            {
                g.SetFont(font); g.Clear(Color.Transparent); g.DrawText(font.LayoutText(text), 4, 4);
                return driver.ReadArgb(screen);
            }
            int[] expected = Draw(colr), actual = Draw(svg);
            long error = 0;
            int ink = 0;
            for (int i = 0; i < actual.Length; i++)
            {
                if (actual[i] == 0 && expected[i] == 0) continue;
                ink++;
                for (int shift = 0; shift < 32; shift += 8)
                    error += Math.Abs((actual[i] >> shift & 255) - (expected[i] >> shift & 255));
            }
            double mean = (double)error / (4 * Math.Max(1, ink));
            if (svg.MeasureTextWidth(text) != colr.MeasureTextWidth(text) || ink < 600 || mean > 6)
                throw new Exception($"SVG U+{scalar:X}: ink {ink}, mean channel difference {mean:F2} of 255.");
        }
        g.PrepareForReuse();
    }

    public static void SvgGradients() => CheckSvgRaster("SvgGradients", "samples-picosvgz.ttf", 19, 27);

    public static void SvgClips() => CheckSvgRaster("SvgClips", "SvgClips.ttf", 1, 4);

    public static void SvgMasks()
    {
        CheckSvgRaster("SvgMasks", "SvgMasks.ttf", 1, 4);
        CheckSvgRaster("SvgMasks", "SvgMaskLayers.ttf", 5, 15);

        using var file = FontFixture.Open("SvgMasks.zip");
        using var archive = new ZipArchive(file);
        FontFace OpenMaskFace(string name)
        {
            using var source = archive.GetEntry(name).Open();
            using var copy = new MemoryStream();
            source.CopyTo(copy);
            return new FontFace(copy.ToArray());
        }

        using var face = OpenMaskFace("SvgMaskEdgeCases.ttf");
        if (face.GetMetrics(1, 64) is not { Paint: not null, Width: 0, Height: 0 })
            throw new Exception("Empty SVG masks must yield empty color glyphs.");
        for (int id = 2; id <= 3; id++)
            if (face.GetMetrics(id, 64) != face.GetMetrics(id, 64, GlyphPresentation.Outline))
                throw new Exception($"Invalid SVG mask in glyph {id} did not fall back to its outline.");
        if (face.GetMetrics(4, 1000) is not { X: 100, Y: -900, Width: 600, Height: 800, Paint.UsesForeground: true })
            throw new Exception("The document mask must constrain glyph bounds and use foreground-dependent paint.");
        var glyph = face.GetMetrics(4, 64);
        var pixels = new byte[4 * glyph.Width * glyph.Height];
        int center = 4 * (glyph.Width * (glyph.Height / 2) + glyph.Width / 2);
        glyph.Paint.Render(glyph, pixels, 0, Color.White);
        if (pixels[center + 3] != 255) throw new Exception("A white foreground must give the luminance mask full coverage.");
        glyph.Paint.Render(glyph, pixels, 0, Color.Black);
        if (pixels.Any(x => x != 0)) throw new Exception("A black foreground must give the luminance mask zero coverage.");

        // CSS Masking makes none within a list and failed local mask references transparent.
        // The SVG 1.1 presentation attribute still follows the legacy reference error handling.
        using var layered = OpenMaskFace("SvgMaskLayers.ttf");
        for (int id = 16; id <= 18; id++)
        {
            var masked = layered.GetMetrics(id, 64);
            if (masked is not { Paint: not null, Width: 0, Height: 0 } ||
                masked.Advance != layered.GetMetrics(id, 64, GlyphPresentation.Outline).Advance)
                throw new Exception($"Transparent CSS mask layers in glyph {id} must preserve the empty SVG glyph and its advance.");
        }
        for (int id = 19; id <= 21; id++)
            if (layered.GetMetrics(id, 64) != layered.GetMetrics(id, 64, GlyphPresentation.Outline))
                throw new Exception($"Legacy or external mask reference in glyph {id} must use the outline fallback.");
    }

    public static void SvgImageMasks()
    {
        CheckSvgRaster("SvgImageMasks", "SvgImageMasks.ttf", 1, 16);

        using var file = FontFixture.Open("SvgImageMasks.zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry("SvgImageMasks.ttf").Open();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var face = new FontFace(copy.ToArray());
        var zero = face.GetMetrics(17, 64);
        if (zero is not { Paint: not null, Width: 0, Height: 0 } ||
            zero.Advance != face.GetMetrics(17, 64, GlyphPresentation.Outline).Advance)
            throw new Exception("A zero-sized image mask must preserve the empty SVG glyph and its advance.");
        for (int id = 18; id <= 21; id++)
            if (face.GetMetrics(id, 64) != face.GetMetrics(id, 64, GlyphPresentation.Outline))
                throw new Exception($"Unusable image mask in glyph {id} must use the outline fallback.");
    }

    public static void SvgLinearMaskGradients()
    {
        CheckSvgRaster("SvgLinearMaskGradients", "SvgLinearMaskGradients.ttf", 1, 10);

        using var file = FontFixture.Open("SvgLinearMaskGradients.zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry("SvgLinearMaskGradients.ttf").Open();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var face = new FontFace(copy.ToArray());
        var glyph = face.GetMetrics(11, 64);
        byte[] pixels = new byte[4 * glyph.Width * glyph.Height];
        glyph.Paint.Render(glyph, pixels, 0, Color.Black);
        int center = 4 * (glyph.Width * (glyph.Height / 2) + glyph.Width / 2);
        if (pixels[center + 3] != 128)
            throw new Exception("Coincident repeating CSS gradient stops must use the CSS Images average.");
        if (face.GetMetrics(12, 64) != face.GetMetrics(12, 64, GlyphPresentation.Outline))
            throw new Exception("A URL containing a gradient expression must preserve the unsupported URL fallback.");
    }

    public static void SvgRadialConicMaskGradients()
    {
        CheckSvgRaster("SvgRadialConicMaskGradients", "SvgRadialConicMaskGradients.ttf", 1, 14);

        using var file = FontFixture.Open("SvgRadialConicMaskGradients.zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry("SvgRadialConicMaskGradients.ttf").Open();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var face = new FontFace(copy.ToArray());
        var glyph = face.GetMetrics(15, 64);
        byte[] pixels = new byte[4 * glyph.Width * glyph.Height];
        glyph.Paint.Render(glyph, pixels, 0, Color.Black);
        int row = 4 * glyph.Width * (glyph.Height / 2);
        if (pixels[row + 3] != 0 || pixels[row + 4 * (glyph.Width / 2) + 3] < 240 ||
            pixels[row + 4 * glyph.Width - 1] != 0)
            throw new Exception("A zero-width CSS radial ellipse must mirror its absolute stops across its center.");
        for (int id = 16; id <= 17; id++)
            if (face.GetMetrics(id, 64) != face.GetMetrics(id, 64, GlyphPresentation.Outline))
                throw new Exception($"Unsupported CSS mask image in glyph {id} must use the outline fallback.");
    }

    public static void SvgStyles()
    {
        CheckSvgRaster("SvgStyles", "SvgStyles.ttf", 1, 9);
        CheckSvgRaster("SvgStyles", "SvgStyles.ttf", 10, 15, errorTolerance: .5);
    }

    public static void SvgMaskCalculations()
    {
        CheckSvgRaster("SvgMaskCalculations", "SvgMaskCalculations.ttf", 1, 12);

        using var file = FontFixture.Open("SvgMaskCalculations.zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry("SvgMaskCalculations.ttf").Open();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var face = new FontFace(copy.ToArray());
        var empty = face.GetMetrics(13, 64);
        if (empty is not { Paint: not null, Width: 0, Height: 0 } ||
            empty.Advance != face.GetMetrics(13, 64, GlyphPresentation.Outline).Advance)
            throw new Exception("A calculated size below zero must clamp to an empty SVG mask and preserve the glyph advance.");
        for (int id = 14; id <= 20; id++)
            if (face.GetMetrics(id, 64) != face.GetMetrics(id, 64, GlyphPresentation.Outline))
                throw new Exception($"Unsupported CSS mask calculation in glyph {id} must use the outline fallback.");
    }

    public static void SvgMaskPolarColors()
    {
        CheckSvgRaster("SvgMaskPolarColors", "SvgMaskPolarColors.ttf", 1, 15);

        using var file = FontFixture.Open("SvgMaskPolarColors.zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry("SvgMaskPolarColors.ttf").Open();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var face = new FontFace(copy.ToArray());
        for (int id = 16; id <= 17; id++)
            if (face.GetMetrics(id, 64) != face.GetMetrics(id, 64, GlyphPresentation.Outline))
                throw new Exception($"Invalid CSS color interpolation method in glyph {id} must use the outline fallback.");
        var glyph = face.GetMetrics(18, 64);
        if (glyph.Paint?.UsesForeground != true) throw new Exception("A polar mask gradient must preserve foreground dependency.");
        byte[] pixels = new byte[4 * glyph.Width * glyph.Height];
        int nearStart = 4 * (glyph.Width * 4 + glyph.Width / 2) + 3;
        glyph.Paint.Render(glyph, pixels, 0, Color.Black);
        if (pixels[nearStart] >= 32) throw new Exception("A black foreground must darken the start of an Oklch gradient.");
        glyph.Paint.Render(glyph, pixels, 0, Color.White);
        if (pixels[nearStart] != 255) throw new Exception("A white foreground must illuminate the full Oklch gradient.");
    }

    public static void SvgMaskWideColors() => CheckSvgRaster("SvgMaskWideColors", "SvgMaskWideColors.ttf", 1, 14);

    public static void SvgMaskColorStops()
    {
        CheckSvgRaster("SvgMaskColorStops", "SvgMaskColorStops.ttf", 1, 7);
        CheckSvgRaster("SvgMaskColorStops", "SvgMaskColorStops.ttf", 9, 9);
        using var file = FontFixture.Open("SvgMaskColorStops.zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry("SvgMaskColorStops.ttf").Open();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var face = new FontFace(copy.ToArray());
        var glyph = face.GetMetrics(8, 64);
        if (glyph.Paint == null) throw new Exception("Missing mask with two unspecified alpha components.");
        byte[] pixels = new byte[4 * glyph.Width * glyph.Height];
        glyph.Paint.Render(glyph, pixels, 0, Color.White);
        if (pixels.AsSpan().ContainsAnyExcept((byte)0)) throw new Exception("Two missing alpha components must render transparent.");
    }

    public static void SvgStrokes() => CheckSvgRaster("SvgStrokes", "SvgStrokes.ttf", 1, 4);

    public static void SvgDashes() => CheckSvgRaster("SvgDashes", "SvgDashes.ttf", 1, 4);

    public static void SvgRgb() => CheckSvgRaster("SvgRgb", "SvgRgb.ttf", 1, 4);

    public static void SvgCssColors()
    {
        CheckSvgRaster("SvgCssColors", "SvgCssColors.ttf", 1, 12);
        string[] invalid = ["hsl(calc(90deg + 20%) 50% 50%)", "hsl(120, 50, 50%)", "hwb(120, 10%, 15%)",
            "color(oklab .5 .2 .1)", "color(display-p3 .2 .3)", "lab(65, 20, 20)", "lch(70 20 23%)"];
        foreach (string color in invalid)
        {
            var document = System.Xml.Linq.XElement.Parse($"<svg><rect width='12' height='12' fill='{color}'/></svg>");
            if (SvgGlyphPaint.Create(document, document, new(), 1000) != null)
                throw new Exception($"Invalid SVG color function {color} must use the outline fallback.");
        }
    }

    public static void SvgPalettes() => CheckSvgRaster("SvgPalettes", "SvgPalettes.ttf", 1, 4);

    public static void SvgVariables()
    {
        CheckSvgRaster("SvgVariables", "SvgVariables.ttf", 1, 10);

        // The declaration can expand far beyond the SVG document's size. A
        // dependent property still sees its fallback when the expansion limit hits.
        var declarations = string.Concat(Enumerable.Range(1, 24).Select(i => $"--v{i}:var(--v{i - 1}) var(--v{i - 1});"));
        CheckFallback("--v0:red;" + declarations, "--v24");
        // CSS Variables §2.3 includes reference edges inside unused fallbacks.
        CheckFallback("--safe:red; --a:var(--b,var(--c)); --b:var(--a); --c:var(--b,var(--safe))", "--c");
        CheckFallback("--safe:red; --a:var(--safe,var(--a))", "--a");

        var combined = Raster("""
            <svg>
                <style>
                    :root { --from: 25%; --width: 4px; }
                    metadata + rect[data-paint] {
                        mask: linear-gradient(black,black) calc(var(--from) + .5px) 1px /
                              calc(var(--width) + 2px) 4px no-repeat;
                    }
                </style>
                <metadata/>
                <rect data-paint='' width='12' height='12' fill='#6879ab'/>
            </svg>
            """);
        var positioned = Raster("<svg><rect x='2' y='1' width='6' height='4' fill='#6879ab'/></svg>");
        if (!positioned.Any(value => value != 0) || !combined.SequenceEqual(positioned))
            throw new Exception("CSS selectors, variables and calculations must share the same mask placement.");

        static byte[] Raster(string svg)
        {
            var document = System.Xml.Linq.XElement.Parse(svg);
            var paint = SvgGlyphPaint.Create(document, document, new(), 1000)
                ?? throw new Exception("Expected a paint for the combined mask fixture.");
            var pixels = new byte[12 * 12 * 4];
            paint.Render(new(null, 0, 1, 1, 0, 0, 0, 12, 12), pixels, 0, Color.Black);
            return pixels;
        }

        static void CheckFallback(string declarations, string variable)
        {
            var document = System.Xml.Linq.XElement.Parse(
                $"<svg style='{declarations}'><rect width='12' height='12' fill='var({variable},#6879ab)'/></svg>");
            var paint = SvgGlyphPaint.Create(document, document, new(), 1000);
            if (paint == null) throw new Exception("An invalid CSS variable should fall back without rejecting the SVG glyph.");
            Span<byte> pixel = stackalloc byte[4];
            paint.Render(new(null, 0, 1, 1, 0, 0, 0, 1, 1), pixel, 0, Color.Black);
            ReadOnlySpan<byte> expected = [0x68, 0x79, 0xab, 0xff];
            if (!pixel.SequenceEqual(expected))
                throw new Exception($"Expected the CSS fallback color for {variable}, got {Convert.ToHexString(pixel)}.");
        }
    }

    public static void SelectPalette()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var resource = app.Resources.Get<FontAsset>(new ResourceId("variation", "Palette"));
        var style = app.Resources.Get<FontStyle>(new ResourceId("variation", "GreenPalette"));
        using var lease = resource.Load();
        if (lease.Value.GetColorPaletteCount() != 2) throw new Exception("Imported face lost its two CPAL palettes.");
        using var red = app.Fonts.Create(resource, 40);
        using var green = app.Fonts.Create(resource, new FontFaceRequest { PaletteIndex = 1 }, 40);
        using var styled = app.Fonts.Create(style, 40);
        using var overridden = app.Fonts.Create(style, new FontFaceRequest { PaletteIndex = 0 }, 40);
        using var missing = app.Fonts.Create(resource, new FontFaceRequest { PaletteIndex = 2 }, 40);
        using var screen = driver.CreateRenderTarget(128, 80);
        var g = screen.GetGraphics(app.Render);
        g.SetColor(Color.White);
        void Check(TrueTypeFont font, uint expected)
        {
            g.SetFont(font);
            var layout = font.LayoutText("ABC");
            if (Math.Abs(layout.Width - 78) > .01f || Math.Abs(font.MeasureTextWidth("ABC") - layout.Width) > .01f ||
                layout.GetCaretPosition(new(1)).X != 26 || layout.Selection(1, 2).Single().Width != 26 || layout.HitTestCaret(26, 0).Offset != 1)
                throw new Exception("Changing the palette altered retained glyph advances or caret geometry.");
            g.Clear(Color.Transparent);
            g.DrawText(layout, 4, 4);
            var readback = driver.ReadArgb(screen);
            for (int column = 0; column < 3; column++)
            {
                int ink = 0;
                for (int y = 0; y < screen.Height; y++)
                for (int x = 4 + 26 * column; x < 4 + 26 * (column + 1); x++)
                    if ((uint)readback[y * screen.Width + x] == expected) ink++;
                if (ink < 100) throw new Exception($"Palette color {expected:X8} in glyph {column + 1} covers only {ink} pixels.");
            }
        }
        Check(red, 0xffff0000); Check(green, 0xff00ff00); Check(styled, 0xff00ff00);
        Check(overridden, 0xffff0000); Check(missing, 0xffff0000); Check(red, 0xffff0000);
        g.PrepareForReuse();
    }

    public static void SvgImages() => CheckSvgRaster("SvgRasterImages", "SvgRasterImages.ttf", 1, 4);

    public static void NotoHandwriting() => CheckSvgRaster("NotoHandwritingSvg", "noto_handwriting-untouchedsvgz.ttf", 7, 12);

    private static void CheckSvgRaster(string fixture, string fontFile, int first, int last, double errorTolerance = 5)
    {
        using var file = FontFixture.Open(fixture + ".zip");
        using var archive = new ZipArchive(file);
        using var source = archive.GetEntry(fontFile).Open();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var face = new FontFace(copy.ToArray());
        for (int id = first; id <= last; id++)
        {
            var glyph = face.GetMetrics(id, 64);
            if (glyph.Paint == null) throw new Exception($"Missing {fixture} paint in glyph {id}.");
            byte[] pixels = new byte[4 * glyph.Width * glyph.Height];
            glyph.Paint.Render(glyph, pixels, 0, Color.Black);
            byte[] reference = new byte[4 * 96 * 96];
            using var expected = archive.GetEntry(id + ".rgba").Open();
            expected.ReadExactly(reference);
            int ink = 0;
            long error = 0;
            for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++)
            {
                int at = 4 * (y * 96 + x), gx = x - glyph.X, gy = y - 64 - glyph.Y;
                int sample = (uint)gx < glyph.Width && (uint)gy < glyph.Height ? 4 * (gy * glyph.Width + gx) : -1;
                if (reference[at + 3] == 0 && (sample < 0 || pixels[sample + 3] == 0)) continue;
                ink++;
                for (int c = 0; c < 4; c++) error += Math.Abs(reference[at + c] - (sample >= 0 ? pixels[sample + c] : 0));
            }
            double mean = (double)error / (4 * Math.Max(1, ink));
            if (ink < 200 || mean > errorTolerance) throw new Exception($"{fixture} glyph {id}: {ink} ink pixels, mean channel error {mean:F2} of 255.");
        }
    }

    public static void ScriptSelection()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var file = FontFixture.Open("ScriptSelectionFixture.ttf");
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        var face = data.Sources.LoadResidentFace(copy.ToArray());
        using var font = new TrueTypeFont(100, 0, new FontStyleDefinition { Font = "ScriptSelection" }, data, _ => face);
        // Each scalar maps to the same glyph (400 units). Its localized form is 700 units.
        float unit = font.MeasureTextWidth("A") / 400;
        foreach (string sample in new[] { "Α", "Б", "Ա", "\U00032500", "\U0001E4D0" })
        {
            var layout = font.LayoutText("A" + sample);
            if (Math.Abs(layout.Width - 1100 * unit) > .01f)
                throw new Exception($"Script-specific locl not selected for {sample}: {layout.Width}, expected {1100 * unit}.");
        }
    }

    public static void LocalizedForms()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Resources.MountAssetCatalog("variation", "variation.catalog", new WindEngine.Assets.LooseAssetStorage(FontFixture.Open));
        var reference = app.Resources.Get<FontAsset>(new ResourceId("variation", "Locale"));
        using var following = app.Fonts.Create(reference, 100);
        using var fixedLocale = app.Fonts.Create(reference, 100, culture: "sr-Cyrl-RS");
        foreach (var (culture, text, width) in new[] {
            ("sr-Cyrl-RS", "Б", 70), ("srp", "Б", 70), ("BG_bg", "Б", 70), ("ru", "Б", 40),
            ("ro-MD", "A", 70), ("hy-AM", "Ա", 70), ("zh-Hant-MO", "一", 90), ("zh-MO-u-nu-latn", "A", 70),
            ("yue-HK-u-nu-latn", "一", 70), ("zh-Hant-TW", "一", 40), ("zh-Hans-HK", "一", 70) })
        {
            app.Fonts.SetCulture(culture);
            if (following.MeasureTextWidth(text) != width || following.LayoutText(text).Width != width || fixedLocale.MeasureTextWidth("Б") != 70)
                throw new Exception($"Incorrect locl or regional selection for {culture} and {text}.");
        }
        foreach (var (culture, expected) in new[] { ("ko-KR", 1), ("zh-hk-u-ca-gregory", 4), ("zh-hant-mo", 4), ("zh-Hans-TW", 2), ("zh-TW-x-hk", 3) })
            if (OpenTypeLanguages.Resolve(culture).CjkFace != expected) throw new Exception($"CJK collection face for {culture}.");
    }

    public static void VariableMetrics()
    {
        // Reference instances from HarfBuzz test/subset/data/expected/mvar_full_instance.
        using var file = FontFixture.Open("NotoSans-VF.abc.ttf");
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        var asset = new FontAsset(copy.ToArray());
        foreach (var (weight, width, xHeight, strikePosition) in new[] { (150, 80, 528, 317), (300, 90, 532, 319) })
        {
            var instance = FontVariations.Instantiate(asset, new Dictionary<string, float> { ["wght"] = weight, ["wdth"] = width }, out _, out _);
            var metrics = new OpenTypeTables(instance, 0)["OS/2"];
            if (metrics.I16(86) != xHeight || metrics.I16(28) != strikePosition)
                throw new Exception($"Variable metrics at wght={weight}, wdth={width}: {metrics.I16(86)}, {metrics.I16(28)}.");
        }
    }

    public static void Lookups()
    {
        using var file = FontFixture.Open("Adobe-OpenType-tests.zip");
        using var archive = new ZipArchive(file);
        int count = 0, featureRanges = 0, concatenationFlags = 0;
        foreach (var suite in archive.Entries.Where(e => e.FullName.StartsWith("tests/", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(suite.Open());
            while (reader.ReadLine() is { } line)
            {
                if (!line.StartsWith("../", StringComparison.Ordinal)) continue;
                var fields = line.Split(';');
                if (fields[1].StartsWith("--features=\"-test[", StringComparison.Ordinal)) featureRanges++;
                if (fields[1].Contains("--show-flags", StringComparison.Ordinal)) { concatenationFlags++; continue; }
                var tables = ReadFont(archive, fields[0][3..]);
                string actual = Shape(tables, Scalars(fields[2]), fields[1]);
                if (actual != fields[3]) throw new Exception($"{suite.Name} {fields[2]} expected {fields[3]}, got {actual}.");
                count++;
            }
        }
        if (count != 274 || featureRanges != 3 || concatenationFlags != 2)
            throw new Exception($"Unexpected Adobe fixture counts: {count} shaped tests, {featureRanges} range tests, {concatenationFlags} flag tests.");
    }

    private static string Shape(OpenTypeTables tables, int[] scalars, string options)
    {
        bool positions = options.EndsWith("--ned", StringComparison.Ordinal);
        int quote = options.IndexOf("\" --single-par --no-clusters --no-glyph-names ", StringComparison.Ordinal);
        if (!options.StartsWith("--features=\"", StringComparison.Ordinal) || quote < 12 ||
            !positions && !options.Contains("--no-positions", StringComparison.Ordinal))
            throw new Exception($"Unsupported fixture options {options}");
        string feature = options[12..quote];
        var ranges = new List<TextFeatureRange>();
        if (feature != "test")
            foreach (string requested in feature.Split(','))
            {
                int start = requested.IndexOf('['), end = requested.IndexOf(']');
                if (start < 0 || end <= start || requested[..start].TrimStart('-') != "test") throw new Exception(requested);
                int value = requested[0] == '-' ? 0 : end + 1 == requested.Length ? 1 : int.Parse(requested.AsSpan(end + 2), CultureInfo.InvariantCulture);
                int index = int.Parse(requested.AsSpan(start + 1, end - start - 1), CultureInfo.InvariantCulture);
                ranges.Add(new("test", value, index, 1));
            }
        var slice = TextFeatureSlice.Create(ranges, scalars.Length);
        var cmap = new OpenTypeCmap(tables["cmap"]);
        var glyphs = scalars.Select((code, i) => new ShapedGlyph(cmap.Glyph(code), code, i, i + 1)).ToList();
        void Apply(bool positioning) => new OpenTypeShaper(tables, "DFLT", null, positioning, glyphs, slice.Empty ? Features : null, ranges: slice).ApplyRequested();
        Apply(false);
        var gdef = tables["GDEF"];
        var classes = gdef.Empty ? default : gdef.Offset(4);
        foreach (var glyph in glyphs) glyph.Advance = classes.Class(glyph.Id) == 3 ? 0 : tables.Advance(glyph.Id);
        Apply(true);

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
        return new(bytes, SfntDirectory.ValidateFont(bytes, 0));
    }

    private static int[] Scalars(string input) => input.Split(',').Select(token =>
        int.Parse(token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
}
