using WindEngine.Graphics.Drawing;
using StbImageWriteSharp;
using WindEngine;
using WindEngine.Fonts;

internal static class EmojiPreview
{
    // dotnet run --project tests/FontSmoke -c Release -- --preview docs/images/noto-color-emoji.png
    internal static void Write(string path)
    {
        const int width = 944, height = 464;
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        using var image = driver.CreateRenderTarget(width, height);
        using var title = app.Fonts.Create(37);
        using var caption = app.Fonts.Create(19);
        using var emoji = app.Fonts.Create(50);
        using var inline = app.Fonts.Create(23);
        var g = image.GetGraphics(app.Render);
        var ink = new Color(28, 41, 51);
        var muted = new Color(79, 97, 106);
        var paper = new Color(250, 248, 242);
        try
        {
            g.Clear(paper);
            void Label(Font font, string value, int x, int y, Color color)
            {
                g.SetFont(font);
                g.SetColor(color);
                g.DrawString(value, x, y);
            }
            void Row(string label, string[] icons, int top)
            {
                g.SetColor(new Color(216, 220, 214));
                g.FillRect(34, top, width - 68, 1);
                Label(caption, label, 36, top + 56, muted);
                for (int i = 0; i < icons.Length; i++)
                {
                    int center = 250 + i * 120;
                    Label(emoji, icons[i], center - emoji.StringWidth(icons[i]) / 2, top + 65, Color.White);
                }
            }
            Label(title, "Noto Color Emoji", 34, 59, ink);
            string version = "WindEngine  /  Emoji 18.0";
            Label(caption, version, width - 34 - caption.StringWidth(version), 55, muted);
            Row("常用表情", ["😀", "🥹", "🦊", "🍣", "🚀", "🎉"], 85);
            Row("组合与旗帜", ["👩🏽‍💻", "👨‍👩‍👧‍👦", "🫱🏽‍🫲🏿", "🇨🇳", "🏳️‍🌈", "1️⃣"], 181);
            Row("18.0 新增", ["🫫", "🫹🏽", "🫌", "🛙", "🪋", "🫝"], 277);
            g.SetColor(ink);
            g.FillRect(0, 379, width, height - 379);
            Label(inline, "今晚一起看流星吗？🌠  出发！🚀", 36, 430, Color.White);
        }
        finally { g.PrepareForReuse(); }

        var rgba = new byte[width * height * 4];
        var pixels = driver.ReadArgb(image);
        for (int i = 0; i < pixels.Length; i++)
        {
            int pixel = pixels[i];
            rgba[4 * i] = (byte)(pixel >> 16);
            rgba[4 * i + 1] = (byte)(pixel >> 8);
            rgba[4 * i + 2] = (byte)pixel;
            rgba[4 * i + 3] = (byte)(pixel >> 24);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        new ImageWriter().WritePng(rgba, width, height, ColorComponents.RedGreenBlueAlpha, file);
    }
}
