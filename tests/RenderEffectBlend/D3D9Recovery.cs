#if WINDOWS
using System.Numerics;
using System.Runtime.CompilerServices;
using WindEngine;
using WindEngine.Graphics.Direct3D9;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using Vector4 = System.Numerics.Vector4;

internal static class D3D9Recovery
{
    // Inject only the loss and cooperative status. All device calls, including Reset, are real.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "deviceLost")]
    private static extern ref bool Lost(D3D9GraphicsDriver driver);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RecoverDevice")]
    private static extern bool Recover(D3D9GraphicsDriver driver, int status);

    public static void Run(RenderContext context, GraphicsHost host, bool legacy)
    {
        var driver = (D3D9GraphicsDriver)context.GraphicsDriver;
        if (driver.HandleDeviceLoss(new InvalidOperationException()) || !driver.TryRecoverDevice())
            throw new Exception("Unrelated errors must not enter recovery.");
        const int red = unchecked((int)0xff0000ff);
        using var image = driver.CreateImage(16, 16);
        driver.SetImageData(image, Enumerable.Repeat(red, 256).ToArray());
        using var output = driver.CreateRenderTarget(16, 16);
        using var ms = context.CreateSceneRenderTarget(16, 16, enableMsaa: true);
        int[] pixels = new int[256];
        MeshVertex3D[] vertices = [
            new(new(-1,-1,.5f), default, default, Vector4.One),
            new(new(1,-1,.5f), default, default, Vector4.One),
            new(new(0,-1,.5f), default, default, Vector4.One)
        ];
        using var mesh = legacy ? null : driver.CreateDynamicMesh(vertices, [0, 1, 2]);
        vertices[2] = new(new(0,1,.5f), default, default, Vector4.One);
        if (mesh != null) driver.UpdateMeshVertices(mesh, vertices);
        for (int pass = 0; pass < 3; pass++)
        {
            using var borrowed = context.BorrowRenderTarget(16, 16);
            var spare = context.BorrowRenderTarget(16, 16);
            var idle = spare.Image;
            spare.Dispose();
            host.BackBufferWidth += 8;
            driver.OnClientSizeChanged();
            if (idle.IsDisposed || borrowed.WasReset) throw new Exception("D3D9 resize invalidated the pool.");
            var target = pass == 2 ? borrowed.Image : pass == 1 ? ms : output;
            using var scope = context.BorrowGraphics(target);
            var g = scope.Graphics;
            Lost(driver) = true;
            if (Recover(driver, unchecked((int)0x88760868))) throw new Exception("Rendered while lost.");
            host.BackBufferWidth += 8;
            driver.OnClientSizeChanged();
            driver.Present();
            bool ready = pass == 0 ? Recover(driver, unchecked((int)0x88760869)) : driver.TryRecoverDevice();
            if (!ready || Lost(driver)) throw new Exception("Reset failed.");
            if (!borrowed.WasReset || !idle.IsDisposed || borrowed.Image.IsDisposed)
                throw new Exception("D3D9 failed to retire temporary content.");
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            g.Clear(Color.Black);
            g.DrawImage(image, 0, 0);
            driver.EndFrame();
            driver.GetImageData(target, pixels);
            if (pixels[136] != red) throw new Exception("Managed texture or offscreen binding lost.");
            if (mesh != null)
            {
                driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                g.Clear(Color.Black);
                driver.ClearDepth();
                driver.DrawMesh(mesh, Matrix4x4.Identity, null, Vector4.One);
                driver.EndFrame();
                driver.GetImageData(target, pixels);
                if (pixels[136] != -1) throw new Exception($"Dynamic mesh after reset: {pixels[136]:x8}");
            }
            driver.Present();
        }
        Console.WriteLine($"PASS D3D9 repeated reset, managed texture, resize, MSAA={ms.ActualSampleCount}, mesh={mesh != null}");
    }
}
#endif
