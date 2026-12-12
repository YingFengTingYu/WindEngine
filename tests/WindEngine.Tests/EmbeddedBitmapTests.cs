using WindEngine.Graphics.Drawing;
using System.Buffers.Binary;
using WindEngine;
using WindEngine.Build;
using WindEngine.Fonts;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Rasterization;
using WindEngine.Resources;

internal static class EmbeddedBitmapTests
{
    public static void Strikes()
    {
        // The synthetic fixture uses the outline of 'd' from SbixFixture.ttf with a
        // one-em advance. Its bitmap metrics differ, including between 12 and 24 ppem.
        using var source = FontFixture.Open("EmbeddedBitmapFixture.ttf");
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        var bytes = buffer.ToArray();
        using var face = new FontFace(bytes);

        Check('A', 3, 2, 7, [255, 0, 255, 0, 255, 0]);                       // EBLC 1 / EBDT 1
        Check('B', 3, 2, 8, [0, 255, 255, 255, 0, 0]);                       // EBLC 3 / EBDT 2
        Check('D', 4, 3, 9, [0, 0, 0, 0, 0, 0, 255, 0, 0, 0, 0, 255]);     // EBLC 4 / EBDT 8
        Check('G', 4, 3, 10, [0, 0, 0, 0, 255, 0, 255, 0, 0, 0, 0, 255]);  // EBDT 9 nesting
        Check('I', 3, 2, 9, [0, 85, 170, 255, 170, 85]);                     // EBDT 6, 2 bpp
        Check('J', 3, 2, 10, [255, 170, 85, 0, 85, 170]);                    // EBDT 7, 2 bpp
        Check('K', 3, 2, 11, [0, 17, 34, 51, 68, 85]);                      // EBLC 2 / EBDT 5, 4 bpp
        Check('L', 3, 2, 12, [102, 119, 136, 153, 170, 187]);                // EBLC 5 / EBDT 5, 4 bpp
        Check('N', 3, 2, 12, [204, 221, 238, 255, 0, 17]);
        Check('O', 2, 2, 8, [35, 91, 135, 217]);                              // EBDT 6, 8 bpp
        Check(' ', 0, 0, 4, []);
        foreach (char letter in "CEFHM二")
        {
            var glyph = face.GetMetrics(face.FindGlyph(letter), 12);
            if (glyph.Bitmap.Exists || glyph.Width == 0 || glyph.Advance != 12)
                throw new Exception($"The outline should replace the missing or invalid bitmap for {letter}.");
        }
        if (face.GetMetrics(face.FindGlyph('A'), 24) is not { Width: 1, Height: 1, X: 4, Y: -4, Advance: 9, Bitmap.PpemY: 24 } ||
            face.GetMetrics(face.FindGlyph('A'), 18).Bitmap.Exists ||
            face.GetMetrics(face.FindGlyph('B'), 12) is not { X: -1, Y: -2 } ||
            face.HasColor(face.FindGlyph(0x1f600), 12))
            throw new Exception("Strike selection, signed bearings or monochrome presentation.");

        void Check(char letter, int width, int height, int advance, ReadOnlySpan<byte> expected)
        {
            var glyph = face.GetMetrics(face.FindGlyph(letter), 12);
            if (glyph.Bitmap is not { Exists: true, PpemX: 12, PpemY: 12 } || glyph.HasColor ||
                glyph.Width != width || glyph.Height != height || glyph.Advance != advance ||
                !glyph.Bitmap.Coverage.Span.SequenceEqual(expected))
                throw new Exception($"Bitmap dimensions, advance or pixels for {letter}.");
        }

        using var data = new MemoryStream();
        using var cff = FontFixture.Open("PaintFixture.otf");
        cff.CopyTo(data);
        var cffRecords = new OpenTypeTables(data.ToArray(), 0).Records.ToDictionary();
        var bitmapRecords = face.Tables.Records.ToDictionary();
        var damaged = face.Tables.Records.ToDictionary();
        uint eblc = OpenTypeTables.Tag("EBLC");
        var locations = damaged[eblc].Bytes.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(locations.AsSpan(12), uint.MaxValue);
        damaged[eblc] = new(locations);
        using var damagedFace = new FontFace(FontVariations.PackTables(damaged, 0x00010000));
        if (damagedFace.GetMetrics(damagedFace.FindGlyph('A'), 12) is not { Bitmap.Exists: false, Width: > 0, Advance: 12 } ||
            damagedFace.GetMetrics(damagedFace.FindGlyph('A'), 24).Bitmap.PpemY != 24)
            throw new Exception("An out-of-bounds index list should fall back without invalidating the other strikes.");

        foreach (string tag in new[] { "COLR", "CPAL" })
            cffRecords.Remove(OpenTypeTables.Tag(tag));
        foreach (string tag in new[] { "EBLC", "EBDT" })
            cffRecords[OpenTypeTables.Tag(tag)] = bitmapRecords[OpenTypeTables.Tag(tag)];
        bitmapRecords.Remove(OpenTypeTables.Tag("glyf"));
        bitmapRecords.Remove(OpenTypeTables.Tag("loca"));
        byte[] openType = FontVariations.PackTables(cffRecords, 0x4f54544f);
        byte[] bitmapOnly = FontVariations.PackTables(bitmapRecords, 0x00010000);
        uint sbix = OpenTypeTables.Tag("sbix");
        using (var colorFile = FontFixture.Open("SbixFixture.ttf"))
        using (var colorBytes = new MemoryStream())
        {
            colorFile.CopyTo(colorBytes);
            using var colorFace = new FontFace(colorBytes.ToArray());
            var png = colorFace.GetMetrics(colorFace.FindGlyph('a'), 16).Bitmap.ImageBytes;
            bitmapRecords[sbix] = new(ColorStrike(png.Span, face.Tables["maxp"].U16(4),
                [face.FindGlyph(0x1f600), face.FindGlyph('C'), face.FindGlyph('二')]));
        }
        byte[] mixedBitmapOnly = FontVariations.PackTables(bitmapRecords, 0x00010000);
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        var directory = Directory.CreateTempSubdirectory("wind-embedded-bitmap-");
        try
        {
            var compiler = new FontCompiler();
            CompiledResource Import(string file, byte[] content, string faceIndex = "0")
            {
                string path = Path.Combine(directory.FullName, file);
                File.WriteAllBytes(path, content);
                return compiler.Compile(new(Path.GetFileNameWithoutExtension(file), "fonts", path,
                    new Dictionary<string, string> { ["face_index"] = faceIndex }));
            }
            var catalog = new TestCatalog("bitmap", [
                Import("Outlined.ttf", bytes), Import("Cff.otf", openType),
                Import("Collection.ttc", Collection(openType, bitmapOnly), "1"), Import("Mixed.ttf", mixedBitmapOnly)
            ]);
            app.Resources.Mount(catalog.Open());
        }
        finally { directory.Delete(true); }

        using var font = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Outlined")), 12);
        using var cffFont = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Cff")), 12);
        using var bitmapFont = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Collection")), 18);
        using var bitmapFontExact = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Collection")), 12);
        using var mixedFont = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Mixed")), 12);
        using var surface = driver.CreateRenderTarget(96, 96);
        var g = surface.GetGraphics(app.Render);
        g.SetColor(new(0, 255, 0));
        try
        {
            int[] Draw(TrueTypeFont selected, string text)
            {
                g.Clear(Color.Transparent);
                var retained = selected.LayoutText(text);
                g.DrawText(retained, 8, 8 + font.Ascent - retained.Lines[0].Baseline);
                return driver.ReadArgb(surface);
            }

            var layout = font.LayoutText("AB");
            if (layout.Width != 15 || font.MeasureTextWidth("AB") != 15 ||
                layout.GetCaretPosition(new(1)).X != 7 || layout.HitTestCaret(7, 0).Offset != 1 ||
                layout.Selection(1, 2).Single() is not { X: 7, Width: 8 } ||
                font.MeasureTextWidth("A A") != 18 || font.MeasureTextWidth("A\tA") != 23 ||
                font.GetRenderBounds("A") != new Rect(1, -3, 3, 2))
                throw new Exception("Bitmap draw, measure, bounds, caret, hit testing, selection and tabs disagree.");

            int[] a = Draw(font, "A");
            int start = (8 + font.Ascent - 3) * surface.Width + 9;
            if (a[start] != unchecked((int)0xff00ff00) || a[start + 1] != 0 ||
                a[start + 2] != unchecked((int)0xff00ff00) ||
                a[start + surface.Width + 1] != unchecked((int)0xff00ff00) ||
                a.Count(p => p != 0) != 3 || !a.SequenceEqual(Draw(bitmapFontExact, "A")) ||
                !a.SequenceEqual(Draw(cffFont, "A")))
                throw new Exception("The 12 ppem monochrome strike must produce the same three tinted pixels in TTF, OTF and TTC.");
            int[] gray = Draw(font, "O");
            if (!gray.Where(p => p != 0).Order().SequenceEqual(new[] { 135, 217, 35, 91 }.Select(level => level << 24 | level << 8).Order()))
                throw new Exception("Grayscale bitmap pixels must retain their coverage and take the requested text color.");

            int[] pair = Draw(font, "AB");
            g.Clear(Color.Transparent);
            g.SetFont(font);
            g.DrawString("AB", 8, 8 + font.Ascent);
            if (!pair.SequenceEqual(driver.ReadArgb(surface))) throw new Exception("Immediate and retained bitmap drawing differ.");
            float nearestAdvance = bitmapFont.MeasureTextWidth("A");
            int nearestPixels = Draw(bitmapFont, "A").Count(pixel => pixel != 0);
            if (Math.Abs(nearestAdvance - 6.75f) > 0.001f || nearestPixels == 0)
                throw new Exception($"Bitmap-only TTC member at 18 ppem returned advance {nearestAdvance} and {nearestPixels} pixels.");
            if (!a.SequenceEqual(Draw(font, "😀︎")) || Draw(font, "😀️").All(p => p == 0 || (p & 0x00ff00ff) == 0))
                throw new Exception("VS15 must keep text bitmaps and VS16 must prefer a color glyph where available.");
            var mixedText = mixedFont.LayoutText("😀︎");
            var mixedColor = mixedFont.LayoutText("😀️");
            int[] textPixels = Draw(mixedFont, "😀︎"), colorPixels = Draw(mixedFont, "😀️");
            if (mixedText.Width != 7 || mixedFont.MeasureTextWidth("😀︎") != 7 ||
                mixedText.Selection(0, 3).Single().Width != 7 || mixedText.HitTestCaret(6, 0).Offset != 3 ||
                !a.SequenceEqual(textPixels) || mixedColor.Width != 12 || colorPixels.All(p => p == 0 || (p & 0x00ff00ff) == 0))
                throw new Exception($"The bitmap-only face must select both presentations. VS15: {mixedText.Width}px, hit {mixedText.HitTestCaret(6, 0).Offset}, " +
                    $"selection {mixedText.Selection(0, 3).Single().Width}px, equal text pixels {a.SequenceEqual(textPixels)}. VS16: {mixedColor.Width}px, " +
                    $"{colorPixels.Count(p => (p & 0x00ff00ff) != 0)} colored pixels.");

            using var mixedFace = new FontFace(mixedBitmapOnly);
            if (!mixedFace.GetMetrics(mixedFace.FindGlyph('C'), 12, GlyphPresentation.Text).Bitmap.HasColor)
                throw new Exception("A bitmap-only face without any text image still has a color fallback.");
            var mixedVertical = mixedFont.LayoutVerticalText("二︎");
            if (mixedVertical.Height != 15 || mixedVertical.Selection(0, 2).Single().Height != 15)
                throw new Exception($"The text selector must preserve the vertical-only monochrome advance, got {mixedVertical.Height}.");
            g.Clear(Color.Transparent);
            g.DrawText(mixedVertical, 8, 8);
            int[] verticalPixels = driver.ReadArgb(surface);
            g.Clear(Color.Transparent);
            g.DrawText(bitmapFontExact.LayoutVerticalText("二"), 8, 8);
            if (!verticalPixels.Contains(unchecked((int)0xff00ff00)) || !verticalPixels.SequenceEqual(driver.ReadArgb(surface)))
                throw new Exception("The vertical-only strike must paint its coverage in the text color.");

            var vertical = font.LayoutVerticalText("一二");
            if (vertical.Height != 29 || vertical.GetCaretPosition(new(1)).Y != 14 ||
                vertical.Selection(1, 2).Single() is not { Y: 14, Height: 15 } ||
                vertical.HitTestCaret(0, 27).Offset != 2)
                throw new Exception("Big and small vertical bitmap metrics must drive the shared vertical layout.");
            g.Clear(Color.Transparent);
            g.DrawText(vertical, 8, 8);
            if (driver.ReadArgb(surface).Count(p => p != 0) != 6)
                throw new Exception("Both upright vertical bitmaps must paint their coverage.");
        }
        finally { g.PrepareForReuse(); }
    }

    public static void Scaling()
    {
        using var source = FontFixture.Open("EmbeddedBitmapFixture.ttf");
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        var fontTables = new OpenTypeTables(buffer.ToArray(), 0).Records.ToDictionary();
        uint eblc = OpenTypeTables.Tag("EBLC"), ebsc = OpenTypeTables.Tag("EBSC");
        byte[] locations = fontTables[eblc].Bytes.ToArray();
        locations[8 + 44] = 6; // Change the first strike to 6 x 12 ppem.
        fontTables[eblc] = new(locations);

        var scales = new byte[8 + 5 * 28];
        BinaryPrimitives.WriteUInt32BigEndian(scales, 0x00020000);
        BinaryPrimitives.WriteUInt32BigEndian(scales.AsSpan(4), 5);
        AddScale(0, 17, 6, 12, 13, -3, 0, 0);
        AddScale(1, 8, 6, 12, 6, -2, 0, 0);
        AddScale(2, 18, 6, 13, 99, -99, 0, 0); // Missing substitute.
        AddScale(3, 24, 6, 12, 99, -99, 0, 0); // Native 24 x 24 glyph takes priority.
        AddScale(4, 21, 12, 12, 14, -4, 8, -8);

        void AddScale(int index, byte target, byte sourceX, byte sourceY, sbyte ascent, sbyte descent, sbyte verticalAscent, sbyte verticalDescent)
        {
            var record = scales.AsSpan(8 + 28 * index, 28);
            record[0] = (byte)ascent;
            record[1] = unchecked((byte)descent);
            record[12] = (byte)verticalAscent;
            record[13] = unchecked((byte)verticalDescent);
            record[24] = record[25] = target;
            record[26] = sourceX;
            record[27] = sourceY;
        }

        fontTables[ebsc] = new(scales);
        byte[] bytes = FontVariations.PackTables(fontTables, 0x00010000);
        // The GPU probe embeds the generated font as a raw TTF resource.
        using (var fixture = FontFixture.Open("EmbeddedBitmapScalingFixture.ttf"))
        {
            var readbackFont = new byte[fixture.Length];
            fixture.ReadExactly(readbackFont);
            if (!bytes.AsSpan().SequenceEqual(readbackFont))
                throw new Exception("The embedded GPU scaling fixture differs from the generated EBSC test font.");
        }
        fontTables.Remove(OpenTypeTables.Tag("glyf"));
        fontTables.Remove(OpenTypeTables.Tag("loca"));
        byte[] bitmapOnly = FontVariations.PackTables(fontTables, 0x00010000);

        using var face = new FontFace(bytes);
        using var bitmapFace = new FontFace(bitmapOnly);
        GlyphMetrics At(char c, int ppem) => face.GetMetrics(face.FindGlyph(c), ppem);
        if (At('A', 17) is not { Width: 9, Height: 3, X: 3, Y: -4, Advance: 20, Bitmap: { PpemX: 17, PpemY: 17 } } ||
            At('B', 17) is not { Width: 9, Height: 3, X: -3, Y: -3, Advance: 23 } ||
            At('A', 8) is not { Width: 4, Height: 1, X: 1, Y: -2, Advance: 9 } ||
            At('O', 17) is not { Bitmap.Exists: false, Width: > 0, Advance: 17 } ||
            At('A', 18) is not { Bitmap.Exists: false, Width: > 0, Advance: 18 } ||
            At('A', 24) is not { Width: 1, Height: 1, X: 4, Y: -4, Advance: 9 } ||
            bitmapFace.GetMetrics(bitmapFace.FindGlyph('A'), 18) is not { Bitmap.PpemY: 24, Advance: 6.75f })
            throw new Exception("EBSC must scale x and y independently, round metrics, and preserve native and fallback strike selection.");

        BinaryPrimitives.WriteUInt32BigEndian(scales.AsSpan(4), uint.MaxValue);
        using var malformed = new FontFace(FontVariations.PackTables(fontTables, 0x00010000));
        if (malformed.GetMetrics(malformed.FindGlyph('A'), 17).Bitmap.PpemY != 12)
            throw new Exception("A truncated EBSC directory must allow nearest-strike fallback.");

        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        var sourceFace = data.Sources.LoadFace(bytes);
        var style = new FontStyleDefinition { Font = "Scaled" };
        using var font = new TrueTypeFont(17, 0, style, data, _ => sourceFace);
        using var small = new TrueTypeFont(8, 0, style, data, _ => sourceFace);
        using var verticalFont = new TrueTypeFont(21, 0, style, data, _ => sourceFace);
        using var fallback = new TrueTypeFont(18, 0, style, data, _ => sourceFace);
        using var native = new TrueTypeFont(24, 0, style, data, _ => sourceFace);
        using var surface = driver.CreateRenderTarget(96, 96);
        var g = surface.GetGraphics(app.Render);
        var tint = new Color(0, 255, 0);
        g.SetColor(tint);
        try
        {
            var layout = font.LayoutText("AB");
            if (Math.Abs(layout.Width - 43) > .001f || font.MeasureTextWidth("AB") != layout.Width ||
                Math.Abs(layout.GetCaretPosition(new(1)).X - 20) > .001f || layout.HitTestCaret(20, 6).Offset != 1 ||
                Math.Abs(layout.Selection(1, 2).Single().Width - 23) > .001f || layout.Height != 16 ||
                layout.Lines[0].Baseline != 13 || font.LayoutText("A\nA").Lines[1].Baseline != 29 ||
                font.Ascent != 13 || font.Height != 16 ||
                font.GetRenderBounds("A") != new Rect(3, -4, 9, 3) ||
                small.Height != 8 || small.Ascent != 6 || fallback.Ascent == 99 || native.Ascent == 99)
                throw new Exception("EBSC glyph and line metrics must agree with measurement, bounds and editing geometry.");

            CheckPixels(font, ["###...###", "###...###", "...###..."], 3, -4);
            CheckPixels(small, ["#..#"], 1, -2);

            var vertical = verticalFont.LayoutVerticalText("一一");
            if (vertical.Width != 16 || vertical.Height != 50 || vertical.GetCaretPosition(new(1)).Y != 25 ||
                vertical.HitTestCaret(2, 48).Offset != 2 ||
                vertical.Selection(1, 2).Single() is not { Width: 16, Y: 25, Height: 25 })
                throw new Exception("EBSC vertical metrics must set column width and advance in the shared layout.");
            g.Clear(Color.Transparent);
            g.DrawText(vertical, 8, 8);
            if (driver.ReadArgb(surface).Count(p => p != 0) != 32)
                throw new Exception("Both scaled vertical glyphs must paint their full grayscale bitmap.");
        }
        finally { g.PrepareForReuse(); }

        void CheckPixels(TrueTypeFont selected, string[] rows, int left, int top)
        {
            var retained = selected.LayoutText("A");
            g.Clear(Color.Transparent);
            g.DrawText(retained, 8, 8);
            var actual = driver.ReadArgb(surface);
            var expected = new int[actual.Length];
            int start = (8 + (int)retained.Lines[0].Baseline + top) * surface.Width + 8 + left;
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                    if (rows[y][x] == '#') expected[start + y * surface.Width + x] = unchecked((int)tint.ToInt());
            if (!actual.SequenceEqual(expected))
                throw new Exception($"Scaled bitmap pixels at ascent {selected.Ascent} do not match the target strike grid.");
            g.Clear(Color.Transparent);
            g.SetFont(selected);
            g.DrawString("A", 8, 8 + selected.Ascent);
            if (!driver.ReadArgb(surface).SequenceEqual(expected))
                throw new Exception("Immediate and retained EBSC drawing must match.");
        }
    }

    private static byte[] Collection(params byte[][] faces)
    {
        int offset = 12 + 4 * faces.Length;
        var bytes = new byte[offset + faces.Sum(face => face.Length)];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, 0x74746366);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), faces.Length);
        for (int i = 0; i < faces.Length; i++)
        {
            var face = faces[i].AsSpan();
            face.CopyTo(bytes.AsSpan(offset));
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(12 + 4 * i), offset);
            int count = BinaryPrimitives.ReadUInt16BigEndian(face[4..]);
            for (int j = 0; j < count; j++)
            {
                int at = 20 + 16 * j;
                int table = BinaryPrimitives.ReadInt32BigEndian(face[at..]);
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset + at), offset + table);
            }
            offset += face.Length;
        }
        return bytes;
    }

    private static byte[] ColorStrike(ReadOnlySpan<byte> png, int glyphCount, ReadOnlySpan<int> glyphs)
    {
        // Single 12 ppem sbix strike with the same valid color image at three glyph IDs.
        const int strike = 12;
        int first = 4 + 4 * (glyphCount + 1), size = 8 + png.Length;
        var bytes = new byte[strike + first + size * glyphs.Length];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, 0x00010001);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), strike);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(strike), 12);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(strike + 2), 72);
        int at = first;
        for (int id = 0; id <= glyphCount; id++)
        {
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(strike + 4 + 4 * id), at);
            if (!glyphs.Contains(id)) continue;
            "png "u8.CopyTo(bytes.AsSpan(strike + at + 4));
            png.CopyTo(bytes.AsSpan(strike + at + 8));
            at += size;
        }
        return bytes;
    }
}
