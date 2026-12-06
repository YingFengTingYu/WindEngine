using WindEngine;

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
        var canvas = context.CreateGraphics(target);
        int[] Render(Action paint)
        {
            driver.BeginFrame((int)DrawMode.Normal, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            canvas.Clear(Color.Black);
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
        canvas.PrepareForReuse();
        Console.WriteLine($"PASS font readback on {driver.RenderDevice.RenderEffectBackend}: retained, bidi, Hangul, vertical and color emoji.");
    }

    private static bool Ink(int pixel) => (pixel & 0x00ffffff) != 0;
    private static bool Colored(int pixel)
    {
        int r = pixel & 255, g = pixel >> 8 & 255, b = pixel >> 16 & 255;
        return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 48;
    }
}
