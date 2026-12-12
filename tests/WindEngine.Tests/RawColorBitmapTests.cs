using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Fonts.OpenType;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;

internal static class RawColorBitmapTests
{
    internal static void VerticalPng()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var fixture = FontFixture.Open("VerticalPngBitmapFixture.ttf");
        using var bytes = new MemoryStream();
        fixture.CopyTo(bytes);
        var face = data.Sources.LoadResidentFace(bytes.ToArray());
        var style = new FontStyleDefinition { Font = "VerticalPng", Smoothing = false };
        using var font = new TrueTypeFont(12, 0, style, data, _ => face);
        using var large = new TrueTypeFont(24, 0, style, data, _ => face);
        using var surface = driver.CreateRenderTarget(80, 80);
        var canvas = surface.GetGraphics(app.Render);
        const int x = 20, y = 20;
        const string text = "一二";
        try
        {
            canvas.SetColor(Color.White);
            // Warm the horizontal cache first. Format 19 keeps the design advance
            // and uses the 24 ppem PNG chosen for the oversampled raster.
            var horizontal = font.LayoutText("二");
            if (font.MeasureTextWidth("二") != 12 || horizontal.Width != 12 ||
                font.GetRenderBounds("二") != new Rect(1, -2, 1, 1))
                throw new Exception("Horizontal CBDT format 19 must use its horizontal bearings and design advance.");
            canvas.Clear(Color.Transparent);
            canvas.DrawText(horizontal, x, y - horizontal.Lines[0].Baseline);
            CheckPixels((new(x + 1, y - 2, 1, 1), 0xff00ffff));
            var outline = font.LayoutText("一");
            canvas.Clear(Color.Transparent);
            canvas.DrawText(outline, x, y - outline.Lines[0].Baseline);
            if (outline.Width != 12 || !driver.ReadArgb(surface).Any(pixel => pixel != 0) ||
                driver.ReadArgb(surface).Any(pixel => (pixel & 0xff) != (pixel >> 8 & 0xff) || (pixel & 0xff) != (pixel >> 16 & 0xff)))
                throw new Exception("Vertical-only CBDT format 17 must use the outline in horizontal layout.");

            var nominal = font.LayoutVerticalText(text, maxHeight: 22);
            CheckLayout(font, nominal, 22, 9);
            int center = x + (int)(nominal.Width / 2);
            var first = (new Rect(center - 2, y + 2, 1, 1), 0x80800000u);
            var second = (new Rect(center + 2, y + 8, 1, 1), 0xc00060c0u);
            canvas.Clear(Color.Transparent);
            canvas.DrawText(nominal, x, y);
            CheckPixels(first, second);
            canvas.Clear(Color.Transparent);
            font.DrawVerticalString(canvas, text, x, y, Color.White, 22);
            CheckPixels(first, second);

            var wrapped = font.LayoutVerticalText(text, maxHeight: 21);
            if (wrapped.Layers[0].Columns != 2 || wrapped.Height != 13 ||
                wrapped.GetCaretPosition(new(1, TextAffinity.Upstream)).Y != 9 || wrapped.GetCaretPosition(new(1)).Y != 0)
                throw new Exception("Column wrapping must use the CBDT strike advances.");

            var enlarged = large.LayoutVerticalText(text, maxHeight: 48);
            CheckLayout(large, enlarged, 48, 20);
            center = x + (int)(enlarged.Width / 2);
            canvas.Clear(Color.Transparent);
            canvas.DrawText(enlarged, x, y);
            CheckPixels((new(center - 4, y + 4, 2, 2), 0xff00ff00),
                (new(center + 4, y + 18, 2, 2), 0xff00ffff));

            var horizontalOnly = font.LayoutVerticalText("三");
            canvas.Clear(Color.Transparent);
            canvas.DrawText(horizontalOnly, x, y);
            if (horizontalOnly.Height != 12 || !driver.ReadArgb(surface).Contains(unchecked((int)0xffffff00)))
                throw new Exception("Horizontal-only CBDT format 17 must retain its pixels and design advance in an upright column.");
        }
        finally { canvas.PrepareForReuse(); }

        static void CheckLayout(TrueTypeFont selected, VerticalTextLayout layout, int height, int stop)
        {
            var caret = layout.GetCaretPosition(new(1));
            var selection = layout.Selection(1, 2).Single();
            if (layout.Layers[0].Columns != 1 || layout.Height != height || selected.MeasureVerticalText(text, height).Y != height ||
                caret.Y != stop || layout.HitTestCaret(caret.X, caret.Y).Offset != 1 ||
                selection.Y != stop || selection.Height != height - stop)
                throw new Exception($"Expected a CBDT column of height {height} and a caret at {stop}, got {layout.Height} and {caret}.");
        }

        void CheckPixels(params (Rect Area, uint Color)[] rectangles)
        {
            var expected = new int[driver.ReadArgb(surface).Length];
            foreach (var (area, color) in rectangles)
                for (int row = area.Y; row < area.Y + area.Height; row++)
                    expected.AsSpan(row * surface.Width + area.X, area.Width).Fill(unchecked((int)color));
            if (!driver.ReadArgb(surface).SequenceEqual(expected))
                throw new Exception("CBDT PNG pixels must use the selected strike and its direction-specific bearings.");
        }
    }

    internal static void Strikes()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var data = new FontCache(app.Render);
        using var fixture = FontFixture.Open("RawColorBitmapFixture.ttf");
        using var bytes = new MemoryStream();
        fixture.CopyTo(bytes);
        var face = data.Sources.LoadResidentFace(bytes.ToArray());
        var outlineTables = face.Tables.Records.ToDictionary();
        outlineTables.Remove(OpenTypeTables.Tag("CBLC"));
        outlineTables.Remove(OpenTypeTables.Tag("CBDT"));
        var outlineFace = data.Sources.LoadResidentFace(FontVariations.PackTables(outlineTables, 0x00010000));
        var style = new FontStyleDefinition { Font = "Fixture", Smoothing = false };
        using var font = new TrueTypeFont(12, 0, style, data, _ => face);
        using var large = new TrueTypeFont(24, 0, style, data, _ => face);
        using var outline = new TrueTypeFont(12, 0, style, data, _ => outlineFace);
        var fallbackStyle = new FontStyleDefinition { Font = "Outline", Fallback = ["Fixture"], Smoothing = false };
        using var fallback = new TrueTypeFont(12, 0, fallbackStyle, data, id => id == "Fixture" ? face : outlineFace);
        using var surface = driver.CreateRenderTarget(64, 64);
        var canvas = surface.GetGraphics(app.Render);
        const int penX = 16, penY = 24;
        try
        {
            var tint = new Color(13, 220, 43);
            canvas.SetColor(tint);
            Check(font, "A", new(-1, -3, 3, 2), 7, [0xffff0000, 0x80008000, 0, 0xff0000ff, 0x40200010, 0xffffff00]);
            Check(font, "B", new(2, -2, 2, 1), 8, [0x80008000, 0xff0000ff]);
            Check(font, "C", new(3, -1, 1, 2), 6, [0xff0080e0, 0x40102030]);
            Check(font, "D", new(-2, -1, 2, 2), 9, [0x80000080, 0, 0, 0x40400000]);
            Check(font, "E", new(1, -4, 2, 1), 8, [0x80000080, 0x20200020]);
            Check(font, "F", new(1, -4, 3, 2), 11, [0xc0004080, 0, 0, 0x40200010, 0xffffbf00, 0]);
            Check(font, "G", new(-1, -5, 3, 2), 10, [0, 0xc0004080, 0, 0x80000080, 0x583c002e, 0xffffbf00]);
            Check(font, "J", new(1, -2, 1, 1), 12, [0x80800000]); // PNG format 17 retains outline advance.
            Check(font, "K", new(0, -3, 1, 1), 9, [0xc0400080]); // A PNG component takes part in the composite.
            Check(large, "A", new(2, -4, 1, 1), 15, [0xff00ffff]);
            if (font.MeasureTextWidth("AB") != 15 || font.LayoutText("AB").GetCaretPosition(new(1)).X != 7)
                throw new Exception("Mixed CBLC bitmap advances disagreed with the positioned glyphs.");

            canvas.SetColor(new(tint.Red, tint.Green, tint.Blue, 128));
            Draw(font, "A");
            if (Pixel(penX, penY - 3) != 0x40004000u)
                throw new Exception("Text opacity should attenuate premultiplied CBLC color and alpha together.");
            canvas.SetColor(tint);
            Draw(font, "A", new(18, 42, 64));
            if (Pixel(penX, penY - 3) != 0xff099520u || Pixel(penX + 1, penY - 3) != 0xff122a40u)
                throw new Exception("A translucent CBLC pixel should blend over the surface and a transparent pixel should leave it intact.");

            foreach (string text in new[] { "H", "I", "L", "M", "二", "A\ufe0e" })
            {
                Draw(outline, text);
                var expected = driver.ReadArgb(surface);
                Draw(font, text);
                if (font.MeasureTextWidth(text) != outline.MeasureTextWidth(text) ||
                    font.GetRenderBounds(text) != outline.GetRenderBounds(text) || !expected.SequenceEqual(driver.ReadArgb(surface)) || expected.All(p => p == 0))
                    throw new Exception($"The outline should replace the unavailable CBLC bitmap for {text}.");
            }

            Check(font, "一", new(1, -3, 2, 2), 7, [0xff00ff00, 0xff0000ff, 0, 0xffff0000]);
            var vertical = font.LayoutVerticalText("一二", maxHeight: 22);
            var selected = vertical.Selection(1, 2).Single();
            if (vertical.Height != 22 || font.MeasureVerticalText("一二", 22).Y != 22 ||
                vertical.GetCaretPosition(new(1)).Y != 9 || selected is not { Y: 9, Height: 13 } ||
                vertical.HitTestCaret(0, 21).Offset != 2)
                throw new Exception("Vertical CBLC advances should determine wrapping, selection and caret geometry.");
            canvas.Clear(Color.Transparent);
            canvas.DrawText(vertical, penX, penY);
            int center = penX + (int)(selected.Width / 2);
            CheckPixels(new(center - 2, penY + 2, 2, 2), [0xff00ff00, 0xff0000ff, 0, 0xffff0000]);
            CheckPixels(new(center + 2, penY + 8, 2, 1), [0xffff00ff, 0x80006010]);
            if (driver.ReadArgb(surface).Count(pixel => pixel != 0) != 5)
                throw new Exception("The vertical bitmaps painted outside their declared bounds.");

            var presentation = fallback.LayoutVerticalText("二\ufe0f");
            if (presentation.Height != 13 || fallback.MeasureTextWidth("二\ufe0f") != 12)
                throw new Exception("The vertical-only CBLC strike should satisfy color fallback only in vertical text.");
            canvas.Clear(Color.Transparent);
            canvas.DrawText(presentation, penX, penY);
            center = penX + (int)(presentation.Width / 2);
            CheckPixels(new(center + 2, penY - 1, 2, 1), [0xffff00ff, 0x80006010]);
        }
        finally { canvas.PrepareForReuse(); }

        uint Pixel(int x, int y) => (uint)driver.ReadArgb(surface)[y * surface.Width + x];

        void Draw(TrueTypeFont selected, string text, Color background = default)
        {
            canvas.Clear(background);
            var layout = selected.LayoutText(text);
            canvas.DrawText(layout, penX, penY - layout.Lines[0].Baseline);
        }

        void Check(TrueTypeFont selected, string text, Rect bounds, int advance, ReadOnlySpan<uint> pixels)
        {
            var layout = selected.LayoutText(text);
            if (layout.Width != advance || selected.MeasureTextWidth(text) != advance || selected.GetRenderBounds(text) != bounds ||
                layout.Selection(0, text.Length).Single().Width != advance)
                throw new Exception($"CBLC geometry for {text}: width {layout.Width}, bounds {selected.GetRenderBounds(text)}.");
            Draw(selected, text);
            CheckPixels(new(penX + bounds.X, penY + bounds.Y, bounds.Width, bounds.Height), pixels);
            int count = 0;
            foreach (uint pixel in pixels)
                if (pixel != 0) count++;
            if (driver.ReadArgb(surface).Count(pixel => pixel != 0) != count)
                throw new Exception($"CBLC drew outside its glyph bounds for {text}.");
            canvas.Clear(Color.Transparent);
            canvas.SetFont(selected);
            canvas.DrawString(text, penX, penY);
            CheckPixels(new(penX + bounds.X, penY + bounds.Y, bounds.Width, bounds.Height), pixels);
        }

        void CheckPixels(Rect bounds, ReadOnlySpan<uint> expected)
        {
            for (int y = 0; y < bounds.Height; y++)
                for (int x = 0; x < bounds.Width; x++)
                {
                    uint actual = Pixel(bounds.X + x, bounds.Y + y), target = expected[y * bounds.Width + x];
                    if (actual != target)
                        throw new Exception($"CBLC pixel ({bounds.X + x},{bounds.Y + y}): expected {target:x8}, got {actual:x8}.");
                }
        }
    }
}
