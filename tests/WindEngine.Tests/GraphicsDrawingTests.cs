using System.Runtime.CompilerServices;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;

internal static class GraphicsDrawingTests
{
    public static void Pixels()
    {
        var driver = new SoftwareGraphicsDriver(new TestHost());
        using var render = new RenderContext(driver);
        using var sprite = driver.CreateImage(5, 5);
        driver.SetImageData(sprite, Enumerable.Range(1, 25).Select(i => unchecked((int)0xFF000000) | i * 0x080503).ToArray());
        using var surface = render.BorrowGraphics();
        Graphics g = surface.Graphics;
        g.Clear(Color.Black);
        g.Translate(2, 1);
        g.SetClipRect(1, 1, 26, 27);
        g.DrawImageBox(new Rect(0, 0, 13, 10), sprite);
        g.DrawImageMirror(sprite, 14, 2);
        g.DrawImageMirror(sprite, new Rect(20, 1, 7, 8), new Rect(1, 1, 3, 3));
        g.DrawImageRotatedF(sprite, 1, 12, Math.PI / 2, 2, 2);
        g.DrawImageF(sprite, 8.25f, 11.5f);
        g.SetScale(2, 1, 14, 11);
        g.DrawImage(sprite, 14, 11, new Rect(1, 0, 4, 5));
        g.SetColor(new Color(100, 200, 80, 128));
        g.DrawRectInside(new Rect(0, 17, 23, 4));
        g.DrawLine(-6, 19, 26, 28);
        g.ClearRect(1, 17, 3, 2);
        g.Translate(.5f, .5f);
        Point[] polygon = [new(-5, 20), new(8, 22), new(21, 21), new(9, 25), new(13, 31), new(1, 26)];
        g.PolyFill(polygon, polygon.Length + 2, false);
        uint hash = 2166136261;
        foreach (int pixel in driver.Framebuffer)
            hash = unchecked((hash ^ (uint)pixel) * 16777619);
        // Full software framebuffer from the pre-refactor drawing path (a030295a).
        Check(hash == 0xEA6F0D07);
    }

    public static void PolygonWorkspace()
    {
        Check(!typeof(Graphics).GetFields().Any(field => field.Name.StartsWith("PF", StringComparison.Ordinal)));
        const int height = 8200;
        var driver = new SoftwareGraphicsDriver(new TestHost(4, height));
        using var render = new RenderContext(driver);
        using var scope = render.BorrowGraphics();
        Graphics g = scope.Graphics;
        g.SetClipRect(1, 0, 2, height);
        Point[] box = [new(0, -2), new(4, -2), new(4, height), new(0, height)];
        Point[] original = [.. box];
        g.PolyFill(box, box.Length, false);
        Check(box.AsSpan().SequenceEqual(original));
        // One span per row, including rows beyond the old 8192-span cut-off.
        for (int y = 0; y < height; y++)
        {
            var row = driver.Framebuffer.Slice(y * 4, 4);
            Check(row[0] == 0 && row[1] == -1 && row[2] == -1 && row[3] == 0);
        }
    }

    public static void Snapshots()
    {
        using var render = new RenderContext(new SoftwareGraphicsDriver(new TestHost()));
        using var font = new ProbeFont();
        using var surface = render.BorrowGraphics();
        Graphics g = surface.Graphics;
        g.Translate(4, 6);
        g.SetScale(2, 3, 5, 8);
        g.SetClipRect(1, 2, 13, 15);
        g.SetFont(font);
        g.SetDrawMode(DrawMode.Screen);
        g.SetColorizeImages(true);
        g.SetFastStretch(true);
        g.SetLinearBlend(true);
        g.WriteColoredString = false;
        g.SetColor(new Color(140, 180, 60, 240));
        g.PushColorMult();
        g.SetColor(new Color(128, 255, 0, 128));
        Color expected = new(70, 180, 0, 120);
        g.PushState();
        g.PopColorMult();
        g.SetColor(Color.Black);
        g.PushColorMult();
        g.SetFont(null);
        g.SetDrawMode(DrawMode.Multiply);
        g.Translate(10, 10);
        g.SetScale(1, 1, 0, 0);
        g.ClearClipRect();
        g.SetFastStretch(false);
        g.SetLinearBlend(false);
        g.SetColorizeImages(false);
        g.WriteColoredString = true;
        g.PushState();
        g.PopColorMult();
        g.SetColor(Color.White);
        g.PopState();
        Check(g.EffectiveColorMult == Color.Black && g.TransX == 14 && g.Font == null);
        g.PopState();
        Check(g.Font == font && g.DrawMode == DrawMode.Screen && g.EffectiveColorMult == expected);
        Check(g.TransX == 4 && g.TransY == 6 && g.ScaleX == 2 && g.ScaleY == 3);
        Check(g.ScaleOrigX == 9 && g.ScaleOrigY == 14 && g.ClippingRectangle.Equals(new FRect(5, 8, 13, 15)));
        Check(g.FastStretch && g.LinearBlend && g.ColorizeImages && !g.WriteColoredString);
        g.SetColor(Color.White);
        Check(g.EffectiveColorMult == new Color(140, 180, 60, 240));
    }

    public static void Allocations()
    {
        using var render = new RenderContext(new SoftwareGraphicsDriver(new TestHost()));
        using var surface = render.BorrowGraphics();
        Graphics g = surface.Graphics;
        g.PushColorMult();
        TriVertex[] triangle = [new(1, 1), new(1, 3), new(3, 1)];
        long states = Measure(() =>
        {
            g.PushState();
            g.PushColorMult();
            g.PushState();
            g.PopState();
            g.PopState();
        });
        long triangles = Measure(() => g.DrawTrianglesTex(render.WhiteImage, triangle, 1));
        long scopes = Measure(() =>
        {
            using var scope = g.Borrow();
            scope.Graphics.Translate(2, 3);
        });
        Point[] large = Enumerable.Range(0, 160)
            .Select(i => new Point((int)(12 + Math.Cos(i * Math.PI / 80) * 10), (int)(12 + Math.Sin(i * Math.PI / 80) * 10))).ToArray();
        long polygons = Measure(() => g.PolyFill(large, large.Length, false));
        Console.WriteLine($"4096 iterations, nested states {states} B, triangle array draws {triangles} B, scopes {scopes} B, 160-point polygons {polygons} B");
        Check(scopes == 0 && polygons == 0);
        Check(states == 0 && triangles == 0);

        static long Measure(Action draw)
        {
            for (int i = 0; i < 512; i++) draw();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4096; i++) draw();
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
    }

    public static void Reuse()
    {
        using var render = new RenderContext(new SoftwareGraphicsDriver(new TestHost()));
        using var font = new ProbeFont();
        using var target = render.CreateSceneRenderTarget(8, 8);
        Graphics g = render.CreateGraphics(target);
        g.SetFont(font);
        g.SetColor(Color.Black);
        g.PushColorMult();
        g.PushState();
        g.PrepareForReuse();
        Graphics next = render.CreateGraphics();
        Check(ReferenceEquals(g, next) && next.Font == null);
        Check(next.DestImage == render.WhiteImage && next.RenderContext.IsScreen && next.EffectiveColorMult == Color.White);
        next.SetFont(font);
        next.Reset();
        Check(next.Font == null);
        next.PrepareForReuse();
    }

    public static void Exceptions()
    {
        using var render = new RenderContext(new SoftwareGraphicsDriver(new TestHost()));
        using var font = new ProbeFont();
        using var target = render.CreateSceneRenderTarget(5, 5);
        using var surface = render.BorrowGraphics(target);
        Graphics g = surface.Graphics;
        using (render.BorrowGraphics()) { }
        int available = render.GraphicsPool.Count;
        try
        {
            g.DrawStringMatrix("fail", Transform2D.Identity, font);
            throw new InvalidOperationException("Expected a font failure.");
        }
        catch (DrawFailure) { }
        Check(render.GraphicsPool.Count == available);
        using var bad = render.CreateSceneRenderTarget(4, 4);
        bad.Dispose();
        try
        {
            render.CreateGraphics(bad);
            throw new InvalidOperationException("Expected a rejected target.");
        }
        catch (ArgumentException) { }
        Check(render.GraphicsPool.Count == available && render.RenderDevice.GetCurrentContext() == g.RenderContext);
    }

    public static void Scopes()
    {
        var driver = new SoftwareGraphicsDriver(new TestHost());
        using var render = new RenderContext(driver);
        using var target = render.CreateSceneRenderTarget(8, 8);
        using var font = new ProbeFont();
        Graphics parent = render.CreateGraphics(target);
        parent.Translate(1, 2);
        parent.SetClipRect(0, 0, 3, 3);
        parent.SetFont(font);
        parent.SetColor(Color.Black);
        parent.PushColorMult();
        parent.SetColor(Color.White);
        parent.Clear(Color.Transparent);
        using (var screen = render.BorrowGraphics())
        {
            screen.Graphics.Clear(Color.Black);
            screen.Graphics.PushTransform(Transform2D.Identity);
            try
            {
                using var child = parent.Borrow();
                Graphics g = child.Graphics;
                Check(g.RenderContext == parent.RenderContext && g.Font == font && g.EffectiveColorMult == Color.Black);
                Check(g.ClippingRectangle == parent.ClippingRectangle);
                g.PopColorMult();
                g.FillRect(0, 0, 8, 8);
                g.PopTransform();
                Check(render.TransformStack.Count == 1);
                g.PushTransform(Transform2D.CreateScale(2, 3));
                g.PushState();
                g.SetFont(null);
                g.Translate(8, 0);
                throw new DrawFailure();
            }
            catch (DrawFailure) { }
            Check(driver.RenderDevice.GetCurrentContext().IsScreen && render.TransformStack.Count == 1);
            Check(parent.Font == font && parent.TransX == 1 && parent.EffectiveColorMult == Color.Black);
            Check(driver.Framebuffer[65] == unchecked((int)0xff000000));
            int[] pixels = new int[64];
            driver.GetImageData(target, pixels);
            Check(pixels[17] == -1 && pixels[20] == 0 && pixels[41] == 0);
        }
        Check(driver.RenderDevice.GetCurrentContext() == parent.RenderContext && render.TransformStack.Count == 0);
        parent.Reset();
        Check(parent.DestImage == target && parent.Font == null && parent.ClippingRectangle == new FRect(-4, -4, 16, 16));
        parent.PrepareForReuse();
        int count = render.GraphicsPool.Count;
        parent.PrepareForReuse();
        Check(render.GraphicsPool.Count == count);
        var lease = render.BorrowGraphics();
        var copy = lease;
        lease.Dispose();
        using var current = render.BorrowGraphics(target);
        copy.Dispose();
        Check(render.GraphicsPool.Count == count - 1 && current.Graphics.DestImage == target);
        try
        {
            _ = copy.Graphics;
            throw new InvalidOperationException("An expired scope exposed the next borrower.");
        }
        catch (ObjectDisposedException) { }
        bool rejected = false;
        try { current.Graphics.PrepareForReuse(); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && current.Graphics.DestImage == target);
    }

    public static void UiException()
    {
        using var app = new TestApp(new SoftwareGraphicsDriver(new TestHost()));
        app.Initialize();
        using var surface = app.Render.BorrowGraphics();
        var root = new UiRoot(new ThrowingNode { Layout = UiLayoutSpec.Fill() }) { DrawWithManager = true };
        app.UI.AddRoot(root);
        root.UpdateViewport(32, 32);
        int count = 0;
        for (int i = 0; i < 2; i++)
        {
            try
            {
                app.UI.Draw(surface.Graphics);
                throw new InvalidOperationException("Expected a UI paint failure.");
            }
            catch (DrawFailure) { }
            if (i == 0) count = app.Render.GraphicsPool.Count;
            Check(count >= 2 && count == app.Render.GraphicsPool.Count);
        }
    }

    public static void Text()
    {
        using var render = new RenderContext(new SoftwareGraphicsDriver(new TestHost()));
        using var scope = render.BorrowGraphics();
        using var font = new ProbeFont { Height = 6, Ascent = 5 };
        Graphics g = scope.Graphics;
        g.SetFont(font);
        Color original = new(17, 34, 51, 100);
        g.SetColor(original);
        Check(g.WriteString("xxA^^^ff0000^Bzz", 0, 0, drawString: false, offset: 2, length: 12) == 9);
        Check(g.Color == original);
        int width = 0, tail = 0, lines = 0;
        int height = g.WriteWordWrapped(new(0, 0, 20, 30), "a^ff0000^b\nc", 6, -1, ref width, -1, ref tail, ref lines, false);
        Check(height == 12 && width == 6 && lines == 1 && tail == 3 && g.Color == original);
        try
        {
            g.DrawStringColor("^ff0000^X", 0, 0);
            throw new InvalidOperationException("Expected a colored text failure.");
        }
        catch (DrawFailure) { }
        Check(g.Color == original);
    }

    private sealed class ThrowingNode : UiNode
    {
        protected override void DrawSelf(Graphics g) => throw new DrawFailure();
    }

    private sealed class DrawFailure : Exception;

    private sealed class ProbeFont : Font
    {
        public override int StringWidth(string text) => text.Length * 3;
        public override void DrawString(Graphics g, int x, int y, string text, Color color, FRect clipRect) => throw new DrawFailure();
    }

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
