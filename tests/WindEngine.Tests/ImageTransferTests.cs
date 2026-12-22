using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Runtime.CompilerServices;
using WindEngine;

internal static class ImageTransferTests
{
    public static void Run()
    {
        var driver = TestGraphics.Create(new TestHost());
        using var render = new RenderContext(driver);
        using var cpu = new MemoryImage(6, 4);
        cpu.EditPixels(pixels => pixels[2 * cpu.PixelWidth + 3] = unchecked((int)0xff102030));
        var first = cpu.GetTexture(driver);
        Check(cpu.IsResident && first == cpu.GetTexture(driver) && !first.IsRenderTarget);
        Check(driver.ReadArgb(first)[15] == cpu.Pixels[15]);
        cpu.EditPixels(pixels => pixels[15] = -1);
        Check(first.IsDisposed && !cpu.IsResident);
        var uploaded = cpu.GetTexture(driver);
        using var outer = driver.CreateImage(uploaded, 1, 1, 4, 3);
        using var inner = driver.CreateImage(outer, 2, 1, 1, 1);
        int[] pixel = new int[1];
        driver.GetImageData(inner, pixel);
        Check(pixel[0] == -1 && driver.ReadArgb(inner) is [-1]);
        driver.SetImageData(inner, [unchecked((int)0xff0000ff)]);
        using var copy = driver.CreateImageCopy(inner);
        Check(copy.Width == 1 && copy.Height == 1 && driver.ReadArgb(copy)[0] == unchecked((int)0xffff0000));
        using var target = driver.CreateRenderTarget(8, 8);
        using (var scope = render.BorrowGraphics(target))
        {
            scope.Graphics.Clear(Color.Transparent);
            scope.Graphics.DrawImage(inner, 1, 1);
        }
        Check(driver.ReadArgb(target)[9] == unchecked((int)0xffff0000));
        var map = target.Lock(Rect.Empty);
        Check(map.Pitch == 32 && map.Bits[9] == unchecked((int)0xffff0000));
        map.Bits[9] = -1;
        target.Unlock();
        Check(driver.ReadArgb(target)[9] == -1);
        using (var scope = render.BorrowGraphics(target)) scope.Graphics.Clear(Color.Black);
        Check(target.Lock(Rect.Empty).Bits[9] == unchecked((int)0xff000000));
        target.Unlock();
        // Mix drawing and region transfers on different rows. An upside-down
        // partial upload must not flip or replace the rest of the render target.
        using (var scope = render.BorrowGraphics(target))
        {
            scope.Graphics.Color = Color.White;
            scope.Graphics.FillRect(0, 0, 8, 1);
        }
        driver.SetImageData(target, new Rect(2, 6, 1, 2), new int[] { unchecked((int)0xff0000ff), unchecked((int)0xffff0000) });
        var rows = driver.ReadArgb(target);
        Check(rows[2] == -1 && rows[10] == unchecked((int)0xff000000));
        Check(rows[50] == unchecked((int)0xffff0000) && rows[58] == unchecked((int)0xff0000ff));
        using (var scope = render.BorrowGraphics(target))
        {
            var g = scope.Graphics;
            g.Clear(Color.Transparent);
            TriVertex[] quad = [new(0, 0, 0, 0), new(8, 0, 1, 0), new(0, 8, 0, 1), new(8, 8, 1, 1)];
            g.DrawTexturedQuad(copy, quad, Color.White, DrawMode.Normal, 0, 0, true, new FRect(1.25, 2.75, 4.5, 3.5));
            g.DrawImage(copy, 7, 7);
        }
        var clipped = driver.ReadArgb(target);
        for (int i = 0; i < clipped.Length; i++)
        {
            bool painted = i == 63 || i % 8 is >= 1 and <= 5 && i / 8 is >= 3 and <= 5;
            Check(clipped[i] == (painted ? unchecked((int)0xffff0000) : 0));
        }
        cpu.Dispose();
        Check(inner.IsDisposed && !copy.IsDisposed);
    }

    public static void ScaleAndRetry()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var image = new MemoryImage(8, 8);
        var upload = image.GetTexture(driver);
        using var view = new ImageView(upload, 2, 2, 4, 4);
        upload.Lock(Rect.Empty);
        Expect<InvalidOperationException>(() => image.SetLogicalSize(4, 6));
        Check(image.Width == 8 && image.Height == 8 && image.PixelWidth == 8);
        Check(upload.Width == 8 && upload.Height == 8 && upload.PixelWidth == 8);
        upload.Unlock();
        Check(ReferenceEquals(upload, image.GetTexture(driver)));
        image.SetLogicalSize(4, 6);
        Check(image.Width == 4 && image.Height == 6 && image.PixelHeight == 8);
        Check(upload.Width == 4 && upload.Height == 6 && upload.PixelHeight == 8);
        Check(ReferenceEquals(upload, image.GetTexture(driver)) && view.Width == 4 && view.TextureWidth == 8);
        Expect<ArgumentOutOfRangeException>(() => image.SetLogicalSize(3, 0));
        Check(image.Width == upload.Width && image.Height == upload.Height);
        upload.SetLogicalSize(8, 8);
        Check(image.GetTexture(driver).Width == 4);
        using var scaledView = new ImageView(upload, 2, 2, 4, 4);
        Check(scaledView.Width == 2 && scaledView.Height == 3);
        var edges = scaledView.TextureCoordinates(new Rect(0, 0, 2, 3), true, true, false);
        Check(edges == (0.75f, 0.25f, 0.25f, 0.75f));
        var locked = upload.Lock(new Rect(1, 2, 2, 3));
        Check(locked.LockRect.Equals(new Rect(2, 2, 4, 5)));
        upload.Unlock();
    }

    public static void Animation()
    {
        var animation = new AnimInfo { AnimType = AnimType.PingPong };
        animation.Compute(4);
        using var sheet = new MemoryImage(120, 90) { AnimInfo = animation, NumCols = 2, NumRows = 2 };
        sheet.SetLogicalSize(80, 40);
        Check(sheet.GetAnimCel(3) == 3 && sheet.GetAnimCelRect(3).Equals(new Rect(40, 20, 40, 20)));
        Check(Enumerable.Range(0, 7).Select(animation.GetCel).SequenceEqual([0, 1, 2, 3, 2, 1, 0]));
        animation.Compute(2);
        Check(Enumerable.Range(0, 6).Select(animation.GetCel).SequenceEqual([0, 1, 0, 1, 0, 1]));
        animation.Compute(1);
        Check(animation.GetCel(-1) == 0 && animation.FrameMap.Count == 0);
        animation.FrameMap.AddRange([2, 0, 1]);
        animation.FrameDelay = 2;
        animation.Compute(4, 3, 4);
        Check(animation.TotalAnimTime == 9 && animation.GetCel(3) == 0 && animation.GetCel(-1) == 1);
        animation.AnimType = AnimType.Once;
        animation.Compute(3);
        Check(animation.TotalAnimTime == 6 && animation.GetCel(99) == 1 && animation.GetCel(0) == 2);
        animation.FrameMap.Clear();
        animation.SetPerFrameDelay(1, 4);
        animation.AnimType = AnimType.Loop;
        animation.Compute(3);
        Check(animation.TotalAnimTime == 8 && animation.GetCel(5) == 1 && animation.GetCel(6) == 2 && animation.GetCel(8) == 0);
    }

    public static void Lifetime()
    {
        using var first = new HeadlessGraphicsDriver(new TestHost());
        using var second = new HeadlessGraphicsDriver(new TestHost());
        using var cpu = new MemoryImage(6, 4);
        cpu.SetLogicalSize(3, 2);
        using var old = new ImageView(cpu, 2, 0, 4, 4);
        Check(old.Width == 2 && old.Height == 2 && old.PixelWidth == 4 && old.TextureWidth == 6);
        Expect<ArgumentOutOfRangeException>(() => cpu.SetLogicalSize(-1, 2));
        Expect<ArgumentOutOfRangeException>(() => new ImageView(old, int.MaxValue, 0, 2, 2));
        var before = cpu.GetTexture(first);
        Expect<ArithmeticException>(() => cpu.EditPixels(pixels =>
        {
            pixels[0] = -1;
            Expect<InvalidOperationException>(() => cpu.GetTexture(first));
            throw new ArithmeticException();
        }));
        var after = cpu.GetTexture(first);
        Check(before.IsDisposed && !after.IsDisposed && first.ReadArgb(after)[0] == -1);
        using var copy = first.CreateImageCopy(after);
        Check(copy.PixelWidth == 6 && copy.PixelHeight == 4 && first.ReadArgb(copy)[0] == -1);
        var other = cpu.GetTexture(second);
        Check(after.IsDisposed && !other.IsDisposed && !copy.IsDisposed);
        Expect<ArgumentException>(() => first.SetImageData(other, new int[24]));
        Expect<ArgumentException>(() => first.CreateImageCopy(other));
        Expect<ArgumentException>(() => first.GetImageData(other, new int[24]));
        Expect<ArgumentException>(() => first.CreateImage(other, 0, 0, 1, 1));
        var map = other.Lock(new Rect(1, 0, 1, 1));
        var nested = other.Lock(Rect.Empty);
        Check(map.LockRect.X == 2 && map.LockRect.Width == 2 && map.Pitch == 24 && map.Bits == nested.Bits);
        nested.Bits[2] = unchecked((int)0xff102030);
        other.Unlock();
        Expect<InvalidOperationException>(() => second.GetImageData(other, new int[24]));
        other.Unlock();
        Check(second.ReadArgb(other)[2] == unchecked((int)0xff102030));
        Expect<InvalidOperationException>(other.Unlock);
        other.Dispose();
        var renewed = cpu.GetTexture(second);
        Check(!renewed.IsDisposed && second.ReadArgb(renewed)[2] == 0);
        cpu.Recreate(3, 2);
        Check(old.IsDisposed && renewed.IsDisposed && cpu.Pixels.Length == 6 && cpu.Width == cpu.PixelWidth && cpu.Height == cpu.PixelHeight);
        Expect<ObjectDisposedException>(() => old.GetRenderSource());
        cpu.SetPixels([1, 2, 3, 4, 5, 6]);
        using var upload = cpu.GetTexture(first);
        Check(first.ReadArgb(upload).AsSpan().SequenceEqual(cpu.Pixels));
        var pixels = new PixelBuffer(3, 2);
        pixels.Row(1).Fill(-1);
        using var destination = first.CreateImage(3, 2);
        pixels.Upload(first, destination);
        Check(first.ReadArgb(destination) is [0, 0, 0, -1, -1, -1]);
        cpu.Dispose();
        Expect<ObjectDisposedException>(() => cpu.Recreate(4, 4));
    }

    public static void Targets()
    {
        var driver = TestGraphics.Create(new TestHost());
        using var render = new RenderContext(driver);
        using var other = new HeadlessGraphicsDriver(new TestHost());
        using var foreign = other.CreateRenderTarget(8, 8);
        using var a = driver.CreateRenderTarget(8, 8);
        using var b = driver.CreateRenderTarget(8, 8);
        using var small = driver.CreateRenderTarget(4, 4);
        using var view = new ImageView(b, 1, 1, 5, 5);
        using var nested = new ImageView(view, 1, 1, 2, 2);
        using var same = new ImageView(b, 2, 2, 2, 2);
        Check(same.IsSameRegion(nested) && !view.IsSameRegion(same) && view.SharesStorageWith(same));
        Expect<ArgumentException>(() => render.CreateGraphics(foreign));
        Expect<ArgumentException>(() => render.CreateGraphics(render.WhiteImage));
        Expect<ArgumentException>(() => render.CreateGraphics(same));
        Expect<InvalidOperationException>(() => a.SetLogicalSize(8, 4));
        Expect<ArgumentException>(() => driver.SetImageData(a, new int[1]));
        Expect<ArgumentOutOfRangeException>(() => driver.SetImageData(a, new Rect(7, 7, 1, 2), new int[2]));
        a.Lock(Rect.Empty);
        Expect<InvalidOperationException>(() => render.CreateGraphics(a));
        a.Unlock();
        var device = driver.RenderDevice;
        if (driver.MaxColorTargets > 1)
        {
            Expect<ArgumentException>(() => render.CreateGraphics(a, a));
            Expect<ArgumentException>(() => render.CreateGraphics(a, small));
            Expect<ArgumentException>(() => render.CreateGraphics(a, foreign));
            using var outputs = render.BorrowGraphics(a, b);
            var g = outputs.Graphics;
            var targets = g.Targets;
            Check(targets.ContainsTarget(nested) && !targets.ContainsTarget(small));
            using (var again = render.BorrowGraphics(a, b))
                Check(again.Graphics.Targets == targets && again.Graphics.Targets.GetHashCode() == targets.GetHashCode());
            Expect<InvalidOperationException>(() => g.DrawImage(nested, 0, 0));
            Expect<ArgumentException>(() => device.BindTargets(new RenderTargetBinding(foreign)));
            Check(device.CurrentTargets == targets);
            g.Clear(Color.White);
        }
        Check(device.CurrentTargets.IsScreen);
        view.Dispose();
        Check(nested.IsDisposed && !b.IsDisposed && !same.IsDisposed);
        Expect<ObjectDisposedException>(() => driver.GetImageData(nested, new int[4]));
        using var scene = render.CreateSceneRenderTarget(16, 16, true);
        if (scene.ActualSampleCount > 1)
        {
            Expect<NotSupportedException>(() => scene.Lock(Rect.Empty));
            Expect<NotSupportedException>(() => driver.SetImageData(scene, new int[256]));
            using var full = driver.CreateRenderTarget(16, 16);
            Expect<NotSupportedException>(() => render.CreateGraphics(scene, full));
        }
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
