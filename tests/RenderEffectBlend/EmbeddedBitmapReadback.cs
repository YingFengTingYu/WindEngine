using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Resources;

internal static class EmbeddedBitmapReadback
{
    internal static void Run(ResourceManager resources, FontCatalog fonts, DrawingContext canvas, int width,
        string backend, Func<Action, Color, int[]> render)
    {
        const int originX = 8, baseline = 32;
        var background = new Color(13, 29, 53);
        resources.Mount(new BitmapFixtures());
        using var native = fonts.Create(resources.Get<FontAsset>(new("bitmap", "EmbeddedBitmapFixture")), 12);
        using var scaled = fonts.Create(resources.Get<FontAsset>(new("bitmap", "EmbeddedBitmapScalingFixture")), 17);

        // 'B' has a negative left bearing. Its two rows start one pixel below 'A'.
        Check(native, "AB", 15, new(1, -3, 8, 3),
        [
            255,   0, 255, 0, 0,   0,   0,   0,
              0, 255,   0, 0, 0,   0, 255, 255,
              0,   0,   0, 0, 0, 255,   0,   0
        ]);
        Check(native, "I", 9, new(0, -2, 3, 2), [0, 85, 170, 255, 170, 85]); // 2 bpp
        Check(native, "K", 11, new(0, -2, 3, 2), [0, 17, 34, 51, 68, 85]);   // 4 bpp
        Check(native, "O", 8, new(0, -2, 2, 2), [35, 91, 135, 217]);         // 8 bpp

        // EBSC scales a 6 x 12 ppem strike to 17 x 17 ppem. The 3 x 2 source mask becomes 9 x 3.
        if (scaled.Ascent != 13 || scaled.Height != 16 || scaled.LayoutText("A").Lines[0].Baseline != 13)
            throw new InvalidOperationException($"{backend}: EBSC line metrics differ from the fixture.");
        Check(scaled, "A", 20, new(3, -4, 9, 3),
        [
            255, 255, 255,   0,   0,   0, 255, 255, 255,
            255, 255, 255,   0,   0,   0, 255, 255, 255,
              0,   0,   0, 255, 255, 255,   0,   0,   0
        ]);

        void Check(TrueTypeFont font, string text, int advance, Rect bounds, byte[] coverage)
        {
            var layout = font.LayoutText(text);
            float measured = font.MeasureTextWidth(text);
            Rect actualBounds = font.GetRenderBounds(text);
            if (Math.Abs(layout.Width - advance) > .001f || Math.Abs(measured - advance) > .001f || actualBounds != bounds)
                throw new InvalidOperationException(
                    $"{backend}: bitmap '{text}' laid out at {layout.Width}, measured {measured}, and had bounds {actualBounds}. Expected {advance} and {bounds}.");

            var retainedTint = new Color(255, 192, 64);
            var immediateTint = new Color(73, 255, 168);
            CheckPixels(render(() =>
            {
                canvas.SetColor(retainedTint);
                canvas.DrawText(layout, originX, baseline - layout.Lines[0].Baseline);
            }, background), retainedTint, "retained");
            CheckPixels(render(() =>
            {
                canvas.SetFont(font);
                canvas.SetColor(immediateTint);
                canvas.DrawStringF(text, originX, baseline);
            }, background), immediateTint, "immediate");

            void CheckPixels(int[] pixels, Color tint, string mode)
            {
                int Blend(int source, int destination, int alpha) => (source * alpha + destination * (255 - alpha) + 127) / 255;

                for (int i = 0; i < pixels.Length; i++)
                {
                    int x = i % width, y = i / width;
                    int bmpX = x - originX - bounds.X, bmpY = y - baseline - bounds.Y;
                    int alpha = (uint)bmpX < bounds.Width && (uint)bmpY < bounds.Height
                        ? coverage[bmpY * bounds.Width + bmpX] : 0;
                    int red = Blend(tint.Red, background.Red, alpha);
                    int green = Blend(tint.Green, background.Green, alpha);
                    int blue = Blend(tint.Blue, background.Blue, alpha);
                    int expected = unchecked((int)0xff000000) | blue << 16 | green << 8 | red;
                    int actual = pixels[i];
                    // Allow one UNORM rounding step for partially covered pixels.
                    int tolerance = alpha is 0 or 255 ? 0 : 1;
                    if ((uint)actual >> 24 != 255 || Math.Abs((actual & 255) - red) > tolerance ||
                        Math.Abs((actual >> 8 & 255) - green) > tolerance || Math.Abs((actual >> 16 & 255) - blue) > tolerance)
                        throw new InvalidOperationException(
                            $"{backend}: bitmap '{text}' {mode} pixel ({x}, {y}) was {actual:X8}, expected {expected:X8}.");
                }
            }
        }
    }

    private sealed class BitmapFixtures : IResourcePackage
    {
        public string Name => "bitmap";

        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
        [
            new(new("bitmap", "EmbeddedBitmapFixture"), "wind.font", 1, "fonts", "fixture.EmbeddedBitmapFixture.ttf"),
            new(new("bitmap", "EmbeddedBitmapScalingFixture"), "wind.font", 1, "fonts", "fixture.EmbeddedBitmapScalingFixture.ttf")
        ];

        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained)
        {
            using var source = typeof(BitmapFixtures).Assembly.GetManifestResourceStream(descriptor.Path)
                ?? throw new FileNotFoundException(descriptor.Path);
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            return new(bytes.ToArray());
        }

        public void Dispose() { }
    }
}
