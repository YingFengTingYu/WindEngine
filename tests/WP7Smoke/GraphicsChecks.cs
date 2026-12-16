using System;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.WP7;
using WindEngine.Textures;
using Vec3 = System.Numerics.Vector3;
using Vec4 = System.Numerics.Vector4;
using Matrix = System.Numerics.Matrix4x4;

namespace WP7Smoke
{
    internal static class GraphicsChecks
    {
        internal static void Run(RenderContext context)
        {
            var driver = (XnaGraphicsDriver)context.GraphicsDriver;
            using var target = driver.CreateRenderTarget(32, 16);
            var scope = context.BorrowGraphics(target);
            try
            {
                var g = scope.Graphics;
                g.Clear(new Color(64, 32, 16, 128));
                g.Color = new Color(128, 64, 32, 128);
                g.DrawMode = DrawMode.Screen;
                g.FillRect(0, 0, 8, 8);
                g.DrawMode = DrawMode.Multiply;
                g.FillRect(8, 0, 8, 8);
                g.DrawMode = DrawMode.SourceAlphaDestinationAlpha;
                g.FillRect(16, 0, 8, 8);
                var a = new TriVertex(24, 0);
                var b = new TriVertex(32, 0);
                var c = new TriVertex(24, 8);
                g.DrawTrianglesTex(context.WhiteImage, new[] { a, b, c, a, b, c }, 2,
                    g.Color, g.DrawMode, 0, 0, false, new FRect(0, 0, 32, 16));
                g.DrawMode = DrawMode.Normal;
                g.SetClipRect(6, 9, 7, 6);
                g.DrawImage(context.WhiteImage, 0, 8, 32, 8);
            }
            finally { scope.Dispose(); }
            Sample(driver, target, 3, 3, 112, 60, 31, 192);
            Sample(driver, target, 11, 3, 48, 20, 9, 192);
            Sample(driver, target, 19, 3, 96, 48, 24, 129);
            Sample(driver, target, 25, 1, 112, 56, 28, 129);
            Sample(driver, target, 5, 11, 64, 32, 16, 128);
            Sample(driver, target, 6, 11, 255, 255, 255, 255);
            Sample(driver, target, 13, 11, 64, 32, 16, 128);
            CheckTextures(driver);
            CheckMeshes(driver, target);
            CheckCompressed(driver, target);
            using var scene = context.CreateSceneRenderTarget(16, 16, true);
            if (scene.ActualSampleCount != 1 && scene.ActualSampleCount != 4)
                throw new InvalidOperationException("Unexpected sample count.");
            var sceneScope = context.BorrowGraphics(scene);
            try { sceneScope.Graphics.Clear(new Color(34, 71, 132)); }
            finally { sceneScope.Dispose(); }
            Sample(driver, scene, 2, 2, 34, 71, 132, 255);
        }

        private static void CheckTextures(XnaGraphicsDriver driver)
        {
            foreach (var format in new[] { PixelFormat.kPixelFormat_RGB565, PixelFormat.kPixelFormat_RGBA4444, PixelFormat.kPixelFormat_RGBA5551 })
            {
                ushort red = (ushort)(format == PixelFormat.kPixelFormat_RGB565 ? 0xf800 :
                    format == PixelFormat.kPixelFormat_RGBA4444 ? 0xf00f : 0xf801);
                using var texture = driver.CreateImage(new ushort[] { red, red }, 2, 1, format);
                Sample(driver, texture, 0, 0, 255, 0, 0, 255);
                driver.SetImageData(texture, new Rect(1, 0, 1, 1), new[] { 0x7f402010 });
                Sample(driver, texture, 0, 0, 255, 0, 0, 255);
                Sample(driver, texture, 1, 0, 16, 32, 64, 127);
            }
            var levels = new[] { new AssetMip(2, 2, 0, 16, 8), new AssetMip(1, 1, 16, 4, 4) };
            using var mip = driver.CreateAssetTexture("rgba8888", levels, new byte[20]);
            Sample(driver, mip, 0, 0, 0, 0, 0, 0);
            if (driver.SupportsAssetTexture("bc1", levels) ||
                driver.SupportsAssetTexture("rgba8888", new[] { levels[0], levels[0] }))
                throw new InvalidOperationException("Invalid mip chain accepted.");
        }

        private static void CheckCompressed(XnaGraphicsDriver driver, DeviceImage target)
        {
            foreach (var encoding in new[] { "bc1", "bc2", "bc3" })
            {
                int size = encoding == "bc1" ? 8 : 16;
                var block = new byte[size];
                // A constant, opaque red block. Read the decompressed result through the sampler.
                if (encoding == "bc2") for (int i = 0; i < 8; i++) block[i] = 255;
                if (encoding == "bc3") block[0] = 255;
                block[size - 7] = 0xf8;
                var layout = new[] { new AssetMip(4, 4, 0, size, size) };
                using var tex = driver.CreateAssetTexture(encoding, layout, block);
                var scope = driver.Context.BorrowGraphics(target);
                try
                {
                    scope.Graphics.Clear(Color.Black);
                    scope.Graphics.DrawImage(tex, 0, 0, 4, 4);
                }
                finally { scope.Dispose(); }
                Sample(driver, target, 1, 1, 255, 0, 0, 255);
            }
        }

        private static MeshVertex3D Vertex(float x, float y, float z) =>
            new(new Vec3(x, y, z), default, default, Vec4.One);

        private static void CheckMeshes(XnaGraphicsDriver driver, DeviceImage target)
        {
            var points = new[] { Vertex(-1, -1, .4f), Vertex(1, -1, .4f), Vertex(-1, 1, .4f) };
            var indices = new uint[] { 0, 1, 2 };
            using var first = driver.CreateMesh(points, indices);
            using var moving = driver.CreateDynamicMesh(points, indices);
            var scope = driver.Context.BorrowGraphics(target);
            try
            {
                scope.Graphics.Clear(new Color(0, 0, 0, 0));
                driver.ClearDepth();
                driver.DrawMesh(first, Matrix.Identity, null, new Vec4(1, 0, 0, 1));
                var far = Matrix.Identity;
                far.M43 = .25f;
                driver.DrawMesh(first, far, null, new Vec4(0, 1, 0, 1));
                driver.DrawMesh(moving, Matrix.Identity, null, new Vec4(0, 0, 1, .5f), MeshMaterial3D.Blended);
                points[0] = Vertex(1, 1, .2f);
                driver.UpdateMeshVertices(moving, points);
                driver.DrawMesh(moving, Matrix.Identity, null, new Vec4(0, 1, 0, .7f), .5f);
                driver.DrawMesh(moving, Matrix.Identity, null, new Vec4(1, 1, 0, .2f), .5f);
            }
            finally { scope.Dispose(); }
            Sample(driver, target, 4, 12, 128, 0, 128, 255);
            Sample(driver, target, 27, 3, 0, 255, 0, 255);
        }

        private static void Sample(XnaGraphicsDriver driver, Image texture, int x, int y, int r, int g, int b, int a)
        {
            using var view = driver.CreateImage(texture, x, y, 1, 1);
            var pixels = new int[1];
            driver.GetImageData(view, pixels);
            int p = pixels[0];
            if (Math.Abs((p & 255) - r) > 2 || Math.Abs(((p >> 8) & 255) - g) > 2 ||
                Math.Abs(((p >> 16) & 255) - b) > 2 || Math.Abs(((p >> 24) & 255) - a) > 2)
                throw new InvalidOperationException("Unexpected ABGR at " + x + "," + y + " = " + p.ToString("X8"));
        }
    }
}
