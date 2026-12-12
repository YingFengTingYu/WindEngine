using WindEngine.Assets.Storage;
using WindEngine.Resources.Loaders;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Resources;
using WindEngine.Text;

internal static class FontReadback
{
    internal static void Run(RenderContext context)
    {
        using var resources = new ResourceManager();
        resources.Register(new BinaryResourceLoader());
        resources.Register(new FontAssetLoader());
        resources.MountAssetCatalog("engine", "engine.catalog");
        using var fonts = new FontCatalog(context, resources);
        using var font = fonts.Create(28);
        var driver = context.GraphicsDriver;
        const int width = 240, height = 128;
        using var target = driver.CreateRenderTarget(width, height);
        using var scope = context.BorrowGraphics(target);
        var canvas = scope.Graphics;
        int[] Render(Action paint, Color? background = null)
        {
            driver.BeginFrame((int)DrawMode.Normal, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            canvas.Clear(background ?? Color.Black);
            canvas.SetFont(font);
            canvas.SetColor(Color.White);
            paint();
            driver.EndFrame();
            var rgba = new int[width * height];
            driver.GetImageData(target, rgba);
            return rgba;
        }

        foreach (string text in new[] { "A文", "1\u200fA", "👩🏽‍💻文", "각" })
        {
            var layout = font.LayoutText(text);
            var direct = Render(() => canvas.DrawStringF(text, 8, 8 + layout.Lines[0].Baseline));
            var retained = Render(() => canvas.DrawText(layout, 8, 8));
            if (!direct.AsSpan().SequenceEqual(retained) || retained.Count(Ink) < 20)
                throw new Exception($"{driver.RenderDevice.RenderEffectBackend}: direct and retained pixels for {text} differ or are blank.");
            if (text.Contains("💻") && retained.Count(Colored) < 15) throw new Exception("GPU emoji atlas lost color.");
        }
        var composed = Render(() => canvas.DrawText(font.LayoutText("각"), 8, 8));
        var decomposed = Render(() => canvas.DrawText(font.LayoutText("각"), 8, 8));
        if (!composed.AsSpan().SequenceEqual(decomposed)) throw new Exception("Canonical Hangul readback differs.");
        var vertical = font.LayoutVerticalText("文A😀");
        var column = Render(() => canvas.DrawText(vertical, 8, 8));
        int yellow = column.Count(pixel => (pixel & 255) > 180 && (pixel >> 8 & 255) > 120 && (pixel >> 16 & 255) < 100);
        if (yellow < 15 || !column.Take(width * 45).Any(Ink) || !column.Skip(width * 45).Any(Ink))
            throw new Exception("Vertical font readback is missing glyphs or color.");

        resources.MountAssetCatalog("variation", "variation.catalog", new LooseAssetStorage(
            name => typeof(FontReadback).Assembly.GetManifestResourceStream("fixture." + Path.GetFileName(name)) ?? throw new FileNotFoundException(name)));
        TrueTypeFont Imported(string id, int weight = 400) => fonts.Create(resources.Get<FontAsset>(new ResourceId("variation", id)), new FontFaceRequest(weight), 64);
        int[] DrawImported(TrueTypeFont imported, TextLayout layout, Color color) => Render(() =>
        {
            canvas.SetFont(imported);
            canvas.SetColor(color);
            canvas.DrawText(layout, 8, 8);
        });
        using var svg = Imported("Svg");
        var svgLayout = svg.LayoutText("ABC");
        var green = DrawImported(svg, svgLayout, new Color(0, 255, 0));
        var white = DrawImported(svg, svgLayout, Color.White);
        if (green.Count(p => (p & 0xffffff) == 0x00ff00) < 10 || green.Count(p => (p & 0xffffff) == 0x0000ff) < 10 ||
            white.Any(p => (p & 0xffffff) == 0x00ff00) || !green.SequenceEqual(DrawImported(svg, svgLayout, new Color(0, 255, 0))))
            throw new Exception("GPU SVG atlas lost the glyph palette or reused the wrong foreground color.");
        int[] prior = null;
        foreach (int weight in new[] { 400, 900 })
        {
            using var member = Imported("CollectionPaint", weight);
            using var standalone = Imported("PaintFixture", weight);
            var fromCollection = DrawImported(member, member.LayoutText("AB"), Color.White);
            if (!fromCollection.SequenceEqual(DrawImported(standalone, standalone.LayoutText("AB"), Color.White)) ||
                fromCollection.Count(Colored) < 15 || prior != null && prior.SequenceEqual(fromCollection))
                throw new Exception($"GPU variable-color TTC readback differs at weight {weight}.");
            prior = fromCollection;
        }
        EmbeddedBitmapReadback.Run(resources, fonts, canvas, width, driver.RenderDevice.RenderEffectBackend,
            (paint, background) => Render(paint, background));
        Console.WriteLine($"PASS font readback on {driver.RenderDevice.RenderEffectBackend}: retained, bidi, Hangul, vertical, emoji, SVG, variable-color TTC, EBDT/EBLC and EBSC.");
    }

    private static bool Ink(int pixel) => (pixel & 0x00ffffff) != 0;
    private static bool Colored(int pixel)
    {
        int r = pixel & 255, g = pixel >> 8 & 255, b = pixel >> 16 & 255;
        return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 48;
    }
}
