using System.Buffers.Binary;
using WindEngine;
using WindEngine.Build;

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
        using var face = new StbFontFace(bytes);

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
        using var damagedFace = new StbFontFace(FontVariations.PackTables(damaged, 0x00010000));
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
        using var driver = new SoftwareGraphicsDriver(new TestHost());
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
                Import("Collection.ttc", Collection(openType, bitmapOnly), "1")
            ]);
            app.Resources.Mount(catalog.Open());
        }
        finally { directory.Delete(true); }

        using var font = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Outlined")), 12);
        using var cffFont = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Cff")), 12);
        using var bitmapFont = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Collection")), 18);
        using var bitmapFontExact = app.Fonts.Create(app.Resources.Get<FontAsset>(new("bitmap", "Collection")), 12);
        using var surface = (MemoryImage)driver.CreateImage(96, 96);
        var g = surface.GetGraphics(app.Render);
        g.SetColor(new(0, 255, 0));
        try
        {
            int[] Draw(TrueTypeFont selected, string text)
            {
                g.Clear(Color.Transparent);
                var retained = selected.LayoutText(text);
                g.DrawText(retained, 8, 8 + font.Ascent - retained.Lines[0].Baseline);
                return surface.Bits.ToArray();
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
            if (!pair.SequenceEqual(surface.Bits)) throw new Exception("Immediate and retained bitmap drawing differ.");
            float nearestAdvance = bitmapFont.MeasureTextWidth("A");
            int nearestPixels = Draw(bitmapFont, "A").Count(pixel => pixel != 0);
            if (Math.Abs(nearestAdvance - 6.75f) > 0.001f || nearestPixels == 0)
                throw new Exception($"Bitmap-only TTC member at 18 ppem returned advance {nearestAdvance} and {nearestPixels} pixels.");
            if (!a.SequenceEqual(Draw(font, "😀︎")) || Draw(font, "😀️").All(p => p == 0 || (p & 0x00ff00ff) == 0))
                throw new Exception("VS15 must keep text bitmaps and VS16 must prefer a color glyph where available.");

            var vertical = font.LayoutVerticalText("一二");
            if (vertical.Height != 29 || vertical.GetCaretPosition(new(1)).Y != 14 ||
                vertical.Selection(1, 2).Single() is not { Y: 14, Height: 15 } ||
                vertical.HitTestCaret(0, 27).Offset != 2)
                throw new Exception("Big and small vertical bitmap metrics must drive the shared vertical layout.");
            g.Clear(Color.Transparent);
            g.DrawText(vertical, 8, 8);
            if (surface.Bits.Count(p => p != 0) != 6)
                throw new Exception("Both upright vertical bitmaps must paint their coverage.");
        }
        finally { g.PrepareForReuse(); }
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
}
