using WindEngine;
using WindEngine.UI;

internal static class FontRenderingContractTests
{
    private sealed class TextNode : UiNode
    {
        internal void Paint(Graphics g, Font font, string text, float x, float baseline, bool centered)
        {
            if (centered) DrawCenteredText(g, font, text, Color.White, new(x, baseline));
            else DrawText(g, font, text, Color.White, new(x, baseline));
        }
    }

    private sealed class DirectionalFont : Font
    {
        protected internal override float MeasureRun(string text, bool? rightToLeft) => text.Length * (rightToLeft == true ? 9 : 6);
        protected internal override TextHitMap GetTextHitMap(string text, bool? rightToLeft)
        {
            bool rtl = rightToLeft == true;
            int width = rtl ? 9 : 6;
            return new(Enumerable.Range(0, text.Length).Select(i =>
            {
                int left = (rtl ? text.Length - 1 - i : i) * width;
                return new TextCell(i, i + 1, left, left + width, rtl);
            }));
        }
        protected internal override void DrawRun(Graphics g, float x, float y, string text, Color color, FRect clip, bool? rightToLeft) =>
            g.FillRect((int)x, (int)y, (int)MeasureRun(text, rightToLeft), 1);
        protected internal override void DrawRunMatrix(Graphics g, Transform2D matrix, string text, Color color, bool? rightToLeft) =>
            g.FillRect((int)matrix.M02, (int)matrix.M12, (int)(MeasureRun(text, rightToLeft) * matrix.M00), (int)matrix.M11);
    }

    public static void AlignedUnwrappedDrawing()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = (MemoryImage)driver.CreateImage(180, 100);
        var g = surface.GetGraphics(app.Render);
        try
        {
            font.ScaleX = 1.25f;
            font.ScaleY = 1.2f;
            const int width = 128, left = 10, baseline = 31;
            const string text = "AV甲\nאב";
            g.SetFont(font);
            g.SetColor(Color.White);
            g.Translate(7, 4);
            g.SetClipRect(0, 0, 145, 78);
            foreach (var (justification, alignment) in new[] { (0, TextAlignment.Center), (1, TextAlignment.Right) })
            {
                var layout = font.LayoutText(text, width, wrap: false, alignment: alignment);
                if (layout.Lines[0].Fragments[0].X == layout.Lines[1].Fragments[0].X)
                    throw new Exception("The two rows need different horizontal offsets.");
                g.Clear(Color.Transparent);
                g.DrawText(layout, left, baseline - layout.Lines[0].Baseline);
                var expected = surface.Bits.ToArray();
                g.Clear(Color.Transparent);
                int measured = g.WriteString("^FFFFFF^" + text, left, baseline, width, justification, drawString: false);
                if (surface.Bits.Any(pixel => pixel != 0)) throw new Exception("Measuring text painted pixels.");
                int drawn = g.WriteString("^FFFFFF^" + text, left, baseline, width, justification);
                if (measured != (int)MathF.Ceiling(layout.Width) || drawn != measured || !expected.Any(pixel => pixel != 0) ||
                    !expected.SequenceEqual(surface.Bits))
                    throw new Exception($"Unwrapped {alignment} drawing and measurements must agree with the retained rows.");
            }
        }
        finally { g.PrepareForReuse(); }
    }

    public static void MatrixTextColor()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var surface = (MemoryImage)driver.CreateImage(160, 90);
        var g = surface.GetGraphics(app.Render);
        try
        {
            const string text = "AV甲👩‍💻";
            var matrix = new Transform2D(1.25f, -.2f, 25, .15f, .9f, 38, 0, 0, 1);
            var parent = new Color(120, 180, 96, 128);
            var child = new Color(210, 170, 90, 224);
            var expectedColor = new Color(parent.Red * child.Red / 255, parent.Green * child.Green / 255,
                parent.Blue * child.Blue / 255, parent.Alpha * child.Alpha / 255);
            g.SetFont(font);
            g.SetClipRect(15, 8, 106, 65);

            int[] Draw(Color? color = null)
            {
                g.Clear(Color.Transparent);
                g.DrawStringMatrix(text, matrix, color: color);
                return surface.Bits.ToArray();
            }

            g.SetColor(child);
            var ordinary = Draw();
            g.SetColor(parent);
            g.PushColorMult();
            g.SetColor(child);
            var multiplied = Draw(expectedColor);
            if (!multiplied.Any(pixel => pixel != 0) || multiplied.SequenceEqual(ordinary) || !Draw().SequenceEqual(multiplied))
                throw new Exception("Matrix text must inherit the current multiplied color and opacity.");
            if (!Draw(child).SequenceEqual(ordinary)) throw new Exception("An explicit matrix tint must be used as supplied.");
            g.PopColorMult();
            if (!Draw().SequenceEqual(ordinary)) throw new Exception("Popping the color multiplier must restore the default matrix tint.");
        }
        finally { g.PrepareForReuse(); }
    }

    public static void ColoredTextLiterals()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        using var surface = (MemoryImage)driver.CreateImage(192, 95);
        var g = surface.GetGraphics(app.Render);
        try
        {
            g.SetFont(font);
            foreach (bool wrap in new[] { false, true })
            foreach (var (source, visible) in new[] { ("x^2 + y == 5", "x^2 + y == 5"), ("A^123456xB", "A^123456xB"),
                ("A^BADHEX^B", "A^BADHEX^B"), ("A^ABCDEF", "A^ABCDEF"), ("A^^B^", "A^B^"), ("A^FFFFFF^B^oldclr^C", "ABC") })
                Compare(source, visible, wrap);
            Compare("A^B C", "A^", true, 2);
            Compare("A^^B C", "A^", true, 3);

            void Compare(string source, string visible, bool wrap, int maxChars = -1)
            {
                var expected = Draw(visible, wrap, colorTags: false, -1);
                var actual = Draw(source, wrap, colorTags: true, maxChars);
                if (actual.Width != expected.Width || actual.Height != expected.Height || !expected.Pixels.Any(pixel => pixel != 0) ||
                    !actual.Pixels.SequenceEqual(expected.Pixels))
                    throw new Exception($"The visible text of '{source}' should be '{visible}' (wrap={wrap}, maxChars={maxChars}).");
            }

            (int Width, int Height, int[] Pixels) Draw(string text, bool wrap, bool colorTags, int maxChars)
            {
                g.Clear(Color.Transparent);
                g.SetColor(Color.White);
                g.WriteColoredString = colorTags;
                int width = 0, height = 0;
                if (wrap) height = g.WriteWordWrapped(new(5, 6, 82, 80), text, -1, -1, ref width, maxChars);
                else width = g.DrawStringColor(text, 5, 30);
                return (width, height, surface.Bits.ToArray());
            }
        }
        finally { g.PrepareForReuse(); }
    }

    public static void WidgetDrawing()
    {
        using var driver = new SoftwareGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(18);
        using var surface = (MemoryImage)driver.CreateImage(240, 100);
        var g = surface.GetGraphics(app.Render);
        var node = new TextNode();
        try
        {
            const float origin = 12, baseline = 36;
            using var custom = new DirectionalFont { Height = 10 };
            var customLine = custom.LayoutText("אב");
            if (customLine.Width != 18 || customLine.GetCaretPosition(new(0)).X != 18 || customLine.HitTestCaret(0, 0).Offset != 2)
                throw new Exception("Custom directional measurements, source cells and carets must share the same run.");
            foreach (int scale in new[] { 1, 2 })
            {
                node.ScaleX = node.ScaleY = scale;
                g.Clear(Color.Transparent);
                node.Paint(g, custom, "אב", 4, 8, false);
                if (surface.Bits.Count(pixel => pixel != 0) != 18 * scale * scale)
                    throw new Exception("Custom drawing must receive the resolved direction even when scaled.");
            }
            node.ScaleX = node.ScaleY = 1;
            foreach (var (composed, decomposed) in new[] { ("é", "e\u0301"), ("Ç", "C\u0327"), ("が", "か\u3099"),
                ("각", "각"), ("Å", "A\u030a"), ("й", "и\u0306") })
            {
                var a = font.LayoutText(composed);
                var b = font.LayoutText(decomposed);
                g.SetColor(Color.White);
                g.Clear(Color.Transparent);
                g.DrawText(a, origin, 4);
                var ink = surface.Bits.ToArray();
                g.Clear(Color.Transparent);
                g.DrawText(b, origin, 4);
                if (a.Width != b.Width || !ink.SequenceEqual(surface.Bits) || b.HitTestCaret(b.Width, 0).Offset != decomposed.Length ||
                    !a.Selection(0, composed.Length).SequenceEqual(b.Selection(0, decomposed.Length)))
                    throw new Exception($"Canonical forms of {composed} must share pixels and metrics while retaining source offsets.");
                var verticalA = font.LayoutVerticalText(composed);
                var verticalB = font.LayoutVerticalText(decomposed);
                if (verticalA.Height != verticalB.Height || !verticalA.Selection(0, composed.Length).SequenceEqual(verticalB.Selection(0, decomposed.Length)))
                    throw new Exception("Canonical forms disagree in vertical layout for " + composed);
            }
            foreach (string prefix in new[] { "1", "A", "א", "(", "甲" })
            foreach (string body in new[] { "\u200f", "a\u0301", "\u2067אב\u2069", "👩‍💻", "\t", "\r\n" })
            foreach (string suffix in new[] { "A", "ב", "2)" })
            {
                string text = prefix + body + suffix;
                var layout = font.LayoutText(text);
                g.SetColor(Color.White);
                g.Clear(Color.Transparent);
                g.DrawText(layout, origin, baseline - layout.Lines[0].Baseline);
                var expected = surface.Bits.ToArray();
                if (!expected.Any(pixel => pixel != 0)) throw new Exception("Missing reference ink for " + text);
                foreach (bool centered in new[] { false, true })
                {
                    g.Clear(Color.Transparent);
                    node.Paint(g, font, text, centered ? origin + layout.Width / 2 : origin, baseline, centered);
                    if (!expected.SequenceEqual(surface.Bits))
                        throw new Exception($"Widget ink differs from retained layout for {text} (centered={centered}).");
                }
            }
        }
        finally { g.PrepareForReuse(); }
    }
}
