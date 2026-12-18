using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Rendering;
using System.Runtime.CompilerServices;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;

internal static class GraphicsDrawingTests
{
    public static void Commands()
    {
        var capture = new CommandRecorder();
        var driver = new HeadlessGraphicsDriver(new TestHost(), capture);
        using var render = new RenderContext(driver);
        using var source = driver.CreateImage(4, 4);
        using var target = driver.CreateRenderTarget(32, 32);
        using var surface = render.BorrowGraphics(target);
        var g = surface.Graphics;
        g.Clear(Color.Black);
        g.Translate(2, 3);
        g.SetClipRect(2, 1, 12, 12);
        g.SetColor(new Color(120, 60, 30, 128));
        g.SetDrawMode(DrawMode.Additive);
        g.FillRect(-4, -3, 10, 8);
        var transform = Transform2D.CreateScale(2, 3);
        g.PushTransform(transform);
        g.DrawImage(source, 4, 5);
        g.PopTransform();
        var matrix = Transform2D.CreateScale(2, 2);
        matrix.M02 = 12;
        matrix.M12 = 11;
        g.SetLinearBlend(true);
        g.BltMatrix(source, ref matrix, new FRect(0, 0, 32, 32), Color.White, DrawMode.Normal, new Rect(0, 0, 4, 4));
        Check(capture.Commands.Count == 4);
        var clear = capture.Commands[0];
        Check(clear.IsClear && clear.Target.Image == target && clear.Tint == Color.Black);
        var fill = capture.Commands[1];
        Check(fill.Texture == null && fill.Tint == new Color(120, 60, 30, 128) && fill.Mode == DrawMode.Additive);
        Check(fill.Vertices.Min(v => v.X) == 4 && fill.Vertices.Max(v => v.X) == 8 &&
              fill.Vertices.Min(v => v.Y) == 4 && fill.Vertices.Max(v => v.Y) == 8);
        var sprite = capture.Commands[2];
        Check(sprite.Texture == source && sprite.Transform?.M00 == 2 && sprite.Transform?.M11 == 3);
        Check(sprite.Vertices.Min(v => v.U) == 0 && sprite.Vertices.Max(v => v.V) == 1);
        var last = capture.Commands[3];
        Check(last.Transform == null && last.Mode == DrawMode.Normal && last.Tint == Color.White && last.Blend);
        Check(last.Vertices.Min(v => v.X) == 8 && last.Vertices.Max(v => v.X) == 16 &&
              last.Vertices.Min(v => v.Y) == 7 && last.Vertices.Max(v => v.Y) == 15);
        Check(driver.ReadArgb(target).All(p => p == 0));
    }

    public static void SpriteClipping()
    {
        var capture = new CommandRecorder();
        var driver = new HeadlessGraphicsDriver(new TestHost(), capture);
        using var render = new RenderContext(driver);
        using var image = driver.CreateImage(8, 8);
        Rect source = new(2, 1, 4, 6);
        FRect clip = new(.25, .5, 8, 6);
        foreach (bool mirror in new[] { false, true })
        foreach (var dest in new FRect[]
        {
            clip, new(1.25, 2.5, 4, 3), new(-2, -2, 16, 12), new(-1, 1, 3, 2),
            new(8.25, 0, 2, 2), new(10, 1, 4, 3), new(7, 6, -4, -5), new(9, 1, -3, 2),
            new(.2499999999, .5, 8, 6), new(1, 6.49999, 2, 3)
        })
        {
            // Compare with the general quad path, including the exact UVs after clipping.
            capture.Reset();
            capture.BltStretched(image, dest, source, clip, Color.White, 0, false, mirror);
            var actual = capture.Commands.SelectMany(c => c.Vertices).ToArray();
            capture.Reset();
            float x = (float)dest.X, y = (float)dest.Y;
            float right = (float)(dest.X + dest.Width), bottom = (float)(dest.Y + dest.Height);
            float u = mirror ? .75f : .25f, u2 = 1 - u;
            capture.BltTexturedQuad(image, [new(x, y, u, .125f), new(right, y, u2, .125f),
                new(x, bottom, u, .875f), new(right, bottom, u2, .875f)], clip, Color.White, 0, 0, 0, true);
            Check(actual.SequenceEqual(capture.Commands.SelectMany(c => c.Vertices)));
        }

        capture.Reset();
        capture.BltStretched(image, new(double.NaN, 1, 3, 4), source, clip, Color.White, 0, false, false);
        capture.BltStretched(image, new(1, 1, 3, double.PositiveInfinity), source, clip, Color.White, 0, false, false);
        Check(capture.Commands.Count == 0);
        image.Lock(Rect.Empty);
        bool rejected = false;
        try { capture.BltStretched(image, new(100, 100, 2, 2), source, clip, Color.White, 0, false, false); }
        catch (InvalidOperationException) { rejected = true; }
        finally { image.Unlock(); }
        Check(rejected);
    }

    public static void RectangleOutlines()
    {
        var driver = TestGraphics.Create(new TestHost(8, 8));
        using var render = new RenderContext(driver);
        using var scope = render.BorrowGraphics();
        DrawingContext g = scope.Graphics;
        g.SetColor(new Color(255, 255, 255, 128));

        foreach (var (width, height) in new[] { (4, 3), (2, 4), (4, 2), (1, 4), (4, 1), (1, 1), (0, 4), (4, 0), (-1, 3), (3, -1) })
        {
            Rect rect = new(2, 2, width, height);
            g.Clear(Color.Transparent);
            g.DrawRect(rect);
            CheckOutline(rect);
            g.Clear(Color.Transparent);
            g.DrawRect(rect.X, rect.Y, width, height);
            CheckOutline(rect);
            g.Clear(Color.Transparent);
            g.RenderDevice.DrawRect(rect, g.Color, (int)g.DrawMode);
            CheckOutline(rect);
        }

        void CheckOutline(Rect rect)
        {
            Rect interior = new Rect(rect).Inflate(-1, -1);
            var pixels = driver.ReadFrame();
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                bool border = rect.Contains(x, y) && !interior.Contains(x, y);
                int alpha = pixels[y * 8 + x] >>> 24;
                if (alpha != (border ? 128 : 0))
                    throw new InvalidOperationException($"Outline {rect} at ({x}, {y}) has alpha {alpha}.");
            }
        }
    }

    public static void PolygonParity()
    {
        var driver = TestGraphics.Create(new TestHost());
        using var render = new RenderContext(driver);
        using var scope = render.BorrowGraphics();
        DrawingContext g = scope.Graphics;
        g.SetClipRect(4, 2, 22, 26);
        g.SetColor(new Color(255, 255, 255, 128));
        Point[] arrow = [new(16, 0), new(30, 14), new(21, 14), new(21, 30),
            new(11, 30), new(11, 14), new(2, 14), new(16, 0)];
        foreach (bool reverse in new[] { false, true })
        {
            if (reverse) Array.Reverse(arrow);
            g.Clear(Color.Transparent);
            g.PolyFill(arrow, arrow.Length, false);
            var pixels = driver.ReadFrame();
            Check(pixels[12 * 32 + 6] != 0 && pixels[16 * 32 + 6] == 0 && pixels[16 * 32 + 16] != 0);
            Check(pixels[13 * 32 + 27] == 0 && pixels[28 * 32 + 16] == 0);
            foreach (int p in pixels) Check((p >>> 24) is 0 or 128);
        }
        g.Clear(Color.Transparent);
        Point[] crossed = [new(4, 4), new(24, 24), new(4, 24), new(24, 4)];
        g.PolyFill(crossed, crossed.Length, false);
        var result = driver.ReadFrame();
        Check(result[6 * 32 + 14] != 0 && result[21 * 32 + 14] != 0 && result[14 * 32 + 8] == 0);
        g.Clear(Color.Transparent);
        Point[] circle = Enumerable.Range(0, 32).Select(i => new Point(
            16 + (int)Math.Round(Math.Cos(Math.Tau * i / 32) * 10),
            16 + (int)Math.Round(Math.Sin(Math.Tau * i / 32) * 10))).ToArray();
        g.PolyFill(circle, circle.Length, true);
        var disc = driver.ReadFrame();
        Check(disc[16 * 32 + 16] != 0 && disc[7 * 32 + 7] == 0);
    }

    public static void Pixels()
    {
        var pixels = DrawScene(TestGraphics.Create(new TestHost()));
        if (Environment.GetEnvironmentVariable("WIND_TEST_HARDWARE") == "1")
        {
            var reference = DrawScene(new D3D11GraphicsDriver(new TestHost(), 0, useWarp: true));
            // Hardware texture interpolation may round the least significant bit differently.
            for (int i = 0; i < pixels.Length; i++)
                for (int shift = 0; shift < 32; shift += 8)
                    Check(Math.Abs((pixels[i] >> shift & 255) - (reference[i] >> shift & 255)) <= 1);
            pixels = reference;
        }
        uint hash = 2166136261;
        foreach (int pixel in pixels)
            hash = unchecked((hash ^ (uint)pixel) * 16777619);
        Check(hash == 0x4BED44CF);
    }

    private static int[] DrawScene(IGraphicsDriver driver)
    {
        using var render = new RenderContext(driver);
        using var sprite = driver.CreateImage(5, 5);
        driver.SetImageData(sprite, Enumerable.Range(1, 25).Select(i => unchecked((int)0xFF000000) | i * 0x080503).ToArray());
        using var surface = render.BorrowGraphics();
        DrawingContext g = surface.Graphics;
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
        g.DrawRect(new Rect(0, 17, 23, 4));
        g.DrawLine(-6, 19, 26, 28);
        g.ClearRect(1, 17, 3, 2);
        g.Translate(.5f, .5f);
        Point[] polygon = [new(-5, 20), new(8, 22), new(21, 21), new(9, 25), new(13, 31), new(1, 26)];
        g.PolyFill(polygon, polygon.Length + 2, false);
        return driver.ReadFrame().ToArray();
    }

    public static void PolygonWorkspace()
    {
        Check(!typeof(DrawingContext).GetFields().Any(field => field.Name.StartsWith("PF", StringComparison.Ordinal)));
        const int height = 8200;
        var driver = TestGraphics.Create(new TestHost(4, height));
        using var render = new RenderContext(driver);
        using var scope = render.BorrowGraphics();
        DrawingContext g = scope.Graphics;
        g.SetClipRect(1, 0, 2, height);
        Point[] box = [new(0, -2), new(4, -2), new(4, height), new(0, height)];
        Point[] original = [.. box];
        g.PolyFill(box, box.Length, false);
        Check(box.AsSpan().SequenceEqual(original));
        var pixels = driver.ReadFrame();
        for (int y = 0; y < height; y++)
        {
            var row = pixels.Slice(y * 4, 4);
            Check(row[0] == 0 && row[1] == -1 && row[2] == -1 && row[3] == 0);
        }
    }

    public static void Snapshots()
    {
        using var render = new RenderContext(TestGraphics.Create(new TestHost()));
        using var font = new ProbeFont();
        using var surface = render.BorrowGraphics();
        DrawingContext g = surface.Graphics;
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
        using var render = new RenderContext(TestGraphics.Create(new TestHost()));
        using var surface = render.BorrowGraphics();
        DrawingContext g = surface.Graphics;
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
        Check(render.GraphicsDriver.ReadFrame()[12 * 32 + 12] == -1);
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
        using var render = new RenderContext(TestGraphics.Create(new TestHost()));
        using var font = new ProbeFont();
        using var target = render.CreateSceneRenderTarget(8, 8);
        DrawingContext g = render.CreateGraphics(target);
        g.SetFont(font);
        g.SetColor(Color.Black);
        g.PushColorMult();
        g.PushState();
        g.PrepareForReuse();
        DrawingContext next = render.CreateGraphics();
        Check(ReferenceEquals(g, next) && next.Font == null);
        Check(next.DestImage == render.WhiteImage && next.Targets.IsScreen && next.EffectiveColorMult == Color.White);
        next.SetFont(font);
        next.Reset();
        Check(next.Font == null);
        next.PrepareForReuse();
    }

    public static void Exceptions()
    {
        using var render = new RenderContext(TestGraphics.Create(new TestHost()));
        using var font = new ProbeFont();
        using var target = render.CreateSceneRenderTarget(5, 5);
        using var surface = render.BorrowGraphics(target);
        DrawingContext g = surface.Graphics;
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
        Check(render.GraphicsPool.Count == available && render.RenderDevice.CurrentTargets == g.Targets);
    }

    public static void Scopes()
    {
        var driver = TestGraphics.Create(new TestHost());
        using var render = new RenderContext(driver);
        using var target = render.CreateSceneRenderTarget(8, 8);
        using var font = new ProbeFont();
        DrawingContext parent = render.CreateGraphics(target);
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
                DrawingContext g = child.Graphics;
                Check(g.Targets == parent.Targets && g.Font == font && g.EffectiveColorMult == Color.Black);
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
            Check(driver.RenderDevice.CurrentTargets.IsScreen && render.TransformStack.Count == 1);
            Check(parent.Font == font && parent.TransX == 1 && parent.EffectiveColorMult == Color.Black);
            Check(driver.ReadFrame()[65] == unchecked((int)0xff000000));
            int[] pixels = new int[64];
            driver.GetImageData(target, pixels);
            Check(pixels[17] == -1 && pixels[20] == 0 && pixels[41] == 0);
        }
        Check(driver.RenderDevice.CurrentTargets == parent.Targets && render.TransformStack.Count == 0);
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
        using var app = new TestApp(TestGraphics.Create(new TestHost()));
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
        using var render = new RenderContext(TestGraphics.Create(new TestHost()));
        using var scope = render.BorrowGraphics();
        using var font = new ProbeFont { Height = 6, Ascent = 5 };
        DrawingContext g = scope.Graphics;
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
        protected override void DrawSelf(DrawingContext g) => throw new DrawFailure();
    }

    private sealed class DrawFailure : Exception;

    private sealed class ProbeFont : Font
    {
        public override int StringWidth(string text) => text.Length * 3;
        public override void DrawString(DrawingContext g, int x, int y, string text, Color color, FRect clipRect) => throw new DrawFailure();
    }

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
