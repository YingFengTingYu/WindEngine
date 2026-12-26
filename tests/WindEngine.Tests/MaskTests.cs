using WindEngine;
using WindEngine.Animation;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

internal static class MaskTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Verify(int[] pixels, Func<float, float, int> expected)
    {
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 32; x++)
        {
            int alpha = (int)((uint)pixels[y * 32 + x] >> 24);
            int want = expected(x + .5f, y + .5f);
            Check(Math.Abs(alpha - want) <= 1, $"Mask ({x}, {y}) alpha {alpha}, expected {want}.");
        }
    }

    public static void Geometry()
    {
        var driver = TestGraphics.Create(new TestHost(32, 24));
        using RenderContext render = new(driver);
        using var target = render.CreateSceneRenderTarget(32, 24);
        using var scope = render.BorrowGraphics(target);
        DrawingContext g = scope.Graphics;
        var path = new Path2D().MoveTo(2, 2).LineTo(28, 2).LineTo(28, 21)
            .LineTo(21, 21).LineTo(21, 8).LineTo(8, 8).LineTo(8, 21).LineTo(2, 21);
        Mask concave = Mask.Path(path);
        path.MoveTo(0, 0);
        Check(concave.GetAlpha(10, 12) == 0 && concave.GetAlpha(5, 12) == 255, "Path snapshot or parity");
        Mask circle = Mask.Circle(14, 12, 9);
        Mask rounded = Mask.RoundedRectangle(new(3, 2, 24, 18), 4);
        Mask crossing = Mask.Polygon([new(1, 2), new(29, 20), new(1, 20), new(29, 2)]);
        foreach (Mask shape in new[] { concave, circle, rounded, crossing, Mask.Ellipse(new(2, 4, 18, 12)) })
        {
            foreach (Mask m in new[] { shape, shape.Inverted(), shape.Inverted().Inverted() })
            {
                g.Clear(Color.Transparent);
                using (g.PushMask(m)) g.FillRect(0, 0, 32, 24);
                Verify(driver.ReadArgb(target), (x, y) => m.GetAlpha(x, y));
            }
        }

        g.Clear(Color.Transparent);
        g.Translate(2, 1);
        g.SetClipRect(0, 0, 27, 21);
        using (g.PushMask(concave))
        {
            g.PushState();
            using (var borrowed = g.Borrow())
            {
                var child = borrowed.Graphics;
                using (child.PushMask(circle.Inverted()))
                {
                    child.PolyFill([new(0, 0), new(32, 0), new(32, 24), new(0, 24)], 4, true);
                }
            }
            g.PopState();
            bool caught = false;
            try { g.DrawImage(target, 0, 0); }
            catch (InvalidOperationException) { caught = true; }
            Check(caught, "Masked draw sampled its destination");
        }
        Verify(driver.ReadArgb(target), (x, y) =>
            x < 29 && y < 22 && concave.GetAlpha(x - 2, y - 1) != 0 && circle.GetAlpha(x - 2, y - 1) == 0 ? 255 : 0);

        g.Reset();
        g.Clear(Color.Transparent);
        MaskScope outer = g.PushMask(concave);
        MaskScope inner = g.PushMask(circle);
        bool rejected = false;
        try { outer.Dispose(); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "Accepted out-of-order disposal");
        inner.Dispose();
        outer.Dispose();
        outer.Dispose();
        g.FillRect(0, 0, 32, 24);
        Verify(driver.ReadArgb(target), (_, _) => 255);

        var stale = g.PushMask(circle);
        g.Reset();
        using (g.PushMask(rounded))
        {
            stale.Dispose();
            g.Clear(Color.Transparent);
            g.FillRect(0, 0, 32, 24);
        }
        Verify(driver.ReadArgb(target), (x, y) => rounded.GetAlpha(x, y));
    }

    public static void Alpha()
    {
        var driver = TestGraphics.Create(new TestHost(32, 24));
        using RenderContext render = new(driver);
        using var texture = driver.CreateImage(4, 2);
        driver.SetImageData(texture, [-1, 0, 0x40000000, -1, -1, unchecked((int)0x80000000), -1, -1]);
        using var view = driver.CreateImage(texture, 1, 0, 2, 2);
        FRect bounds = new(4, 4, 24, 16);
        Mask mask = Mask.Image(view, bounds);
        Check(mask.GetAlpha(5, 5) == 0 && mask.GetAlpha(21, 6) == 64 &&
            mask.GetAlpha(5, 15) == 128 && mask.GetAlpha(20, 15) == 255, "Atlas mask pixels");
        using MemoryImage memory = new(2, 2);
        memory.SetPixels([0, unchecked((int)0x80000000), -1, unchecked((int)0x80000000)]);
        using ImageView column = new(memory, 1, 0, 1, 2);
        Mask half = Mask.Image(column, new FRect(0, 0, 32, 24));
        memory.SetPixels([0, 0, 0, 0]);
        driver.SetImageData(texture, Enumerable.Repeat(-1, 8).ToArray());
        using var target = render.CreateSceneRenderTarget(32, 24);
        using var surface = render.BorrowGraphics(target);
        DrawingContext g = surface.Graphics;
        foreach (Mask m in new[] { mask, mask.Inverted() })
        {
            g.Clear(Color.Transparent);
            using (g.PushMask(half))
            using (g.PushMask(m))
            {
                g.DrawImage(texture, new Rect(0, 0, 32, 24), new Rect(0, 0, 4, 2));
            }
            Verify(driver.ReadArgb(target), (x, y) => (m.GetAlpha(x, y) * 128 + 127) / 255);
        }

        byte[] ramp = Enumerable.Range(0, 768).Select(i => (byte)i).ToArray();
        Mask gradient = Mask.Alpha(ramp, 32, 24, new(0, 0, 32, 24));
        g.Clear(Color.Transparent);
        using (g.PushMask(gradient))
        {
            g.Color = new Color(255, 255, 255, 128);
            g.FillRect(0, 0, 32, 24);
        }
        Verify(driver.ReadArgb(target), (x, y) => (ramp[(int)y * 32 + (int)x] * 128 + 127) / 255);

        driver.SetImageData(texture, Enumerable.Range(0, 8).Select(i => -16777216 + i * 0x202020).ToArray());
        g.Clear(Color.Transparent);
        g.DrawImageRotatedF(texture, 14, 10, .45, 0, 0);
        var original = driver.ReadArgb(target);
        g.Clear(Color.Transparent);
        using (g.PushMask(Mask.Rectangle(new(14, 0, 18, 24))))
            g.DrawImageRotatedF(texture, 14, 10, .45, 0, 0);
        var clipped = driver.ReadArgb(target);
        Check(clipped.Any(p => p != 0), "No rotated sprite");
        for (int i = 0; i < clipped.Length; i++)
        {
            int wanted = i % 32 < 14 ? 0 : original[i];
            Check(Math.Abs((clipped[i] & 255) - (wanted & 255)) <= 1 &&
                (clipped[i] >> 24) == (wanted >> 24), "Changed UV after masking");
        }
    }

    private sealed class SolidNode : UiNode
    {
        protected override void DrawSelf(DrawingContext g)
        {
            g.Color = Color.White;
            g.FillRect(GetAbsoluteBounds().ToRect());
        }
    }

    public static void Ui()
    {
        var driver = TestGraphics.Create(new TestHost(32, 24));
        using RenderContext render = new(driver);
        using var target = render.CreateSceneRenderTarget(32, 24);
        using var surface = render.BorrowGraphics(target);
        UiNode panel = new() { ClipMask = Mask.Circle(5, 4, 3), ScaleX = 2, ScaleY = 2, ScalePivot = new(0, 0) };
        var child = panel.Add(new SolidNode { Layout = UiLayoutSpec.Size(10, 8), HitTestMode = UiHitTestMode.Self });
        panel.Measure(new UiSize(32, 24));
        panel.Arrange(new UiRect(4, 3, 10, 8));
        Check(panel.HitTest(new(14, 11)) == child && panel.HitTest(new(5, 4)) == null, "Local mask hit");
        surface.Graphics.Clear(Color.Transparent);
        panel.DrawTree(surface.Graphics);
        Verify(driver.ReadArgb(target), (x, y) => panel.HitTest(new(x, y)) == child ? 255 : 0);
        panel.ClipMask = null;
        Check(panel.HitTest(new(5, 4)) == child, "Removed mask still blocks the child");
    }
}
