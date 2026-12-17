using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Xna;

namespace XnaPackageSmoke;

// Compile the existing pixel checks against just the package and a caller-owned XNA device.
public static class Renderer
{
    public static void Check(GraphicsDevice device, IGraphicsDriverHost host)
    {
        using var context = new RenderContext(new XnaGraphicsDriver(device, host));
        var driver = context.GraphicsDriver;
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        try { WP7Smoke.GraphicsChecks.Run(context); }
        finally { driver.EndFrame(); }
    }
}
