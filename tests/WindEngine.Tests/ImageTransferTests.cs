using System.Runtime.CompilerServices;
using WindEngine;

internal static class ImageTransferTests
{
    public static void Run()
    {
        var driver = TestGraphics.Create(new TestHost());
        using var render = new RenderContext(driver);
        using var cpu = new MemoryImage(6, 4);
        cpu.Buffer.Row(2)[3] = unchecked((int)0xff102030);
        var first = cpu.GetTexture(driver);
        Check(first == cpu.GetTexture(driver) && !first.IsRenderTarget);
        Check(driver.ReadArgb(first)[15] == cpu.Bits[15]);
        cpu.Bits[15] = -1;
        cpu.MarkBitsChanged();
        Check(first.IsDisposed);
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
        Check(map.Pitch == 32 && ((int[])map.Bits)[9] == unchecked((int)0xffff0000));
        ((int[])map.Bits)[9] = -1;
        target.Unlock();
        Check(driver.ReadArgb(target)[9] == -1);
        using (var scope = render.BorrowGraphics(target)) scope.Graphics.Clear(Color.Black);
        Check(((int[])target.Lock(Rect.Empty).Bits)[9] == unchecked((int)0xff000000));
        target.Unlock();
        // Mix drawing and region transfers on different rows. An upside-down
        // partial upload must not flip or replace the rest of the render target.
        using (var scope = render.BorrowGraphics(target))
        {
            scope.Graphics.SetColor(Color.White);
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

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
