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
