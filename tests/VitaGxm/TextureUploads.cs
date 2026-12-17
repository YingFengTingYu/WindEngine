using System;
using System.Collections.Generic;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;

internal static class TextureUploads
{
    internal static void Check(GxmGraphicsDriver driver, int[] pixels)
    {
        IAssetTextureDriver assets = driver;
        if (!assets.ConsumesUploadBeforeReturn ||
            assets.SupportsAssetTexture("bc7", [new(4, 4, 0, 16, 16)]) ||
            assets.SupportsAssetTexture("rgb565", [new(3, 2, 0, 12, 5)]) ||
            assets.SupportsAssetTexture("rgba8888", [new(2, 2, 0, 16, 8), new(1, 1, 8, 4, 4)]))
            throw new Exception("Invalid GXM capabilities");
        try
        {
            using var truncated = assets.CreateAssetTexture("bc1", [new(4, 4, 0, 8, 8)], new byte[7]);
            throw new Exception("Accepted truncated block");
        }
        catch (ArgumentException) { }

        var expected = new List<(string Name, int X, int Y, int R, int G, int B)>();
        var images = new List<DeviceImage>();
        var device = driver.RenderDevice;
        void Sample(string name, int width, int height, int pitch, int length, byte[] block,
            int r = 255, int g = 0, int b = 0)
        {
            // Deliberately unaligned start, tightly packed source rows.
            var data = new byte[length + 3];
            for (int i = 3; i < data.Length; i += block.Length) block.CopyTo(data, i);
            AssetMip[] levels = [new(width, height, 3, length, pitch)];
            if (!assets.SupportsAssetTexture(name, levels)) throw new Exception("Rejected " + name);
            var image = assets.CreateAssetTexture(name, levels, data);
            images.Add(image);
            Array.Clear(data);
            int x = images.Count * 32;
            device.Blt(image, x, 24, new Rect(0, 0, width, height), Color.White, 0);
            expected.Add((name, x + width - 1, 24 + height - 1, r, g, b));
        }

        try
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            device.Clear(new Color(7, 11, 17));
            Sample("rgba8888", 3, 2, 12, 24, [201, 100, 27, 255], 201, 100, 27);
            Sample("bgra8888", 3, 2, 12, 24, [27, 100, 201, 255], 201, 100, 27);
            Sample("rgba4444", 3, 2, 6, 12, [0x2f, 0xc5], 204, 85, 34);
            Sample("argb4444", 3, 2, 6, 12, [0x52, 0xfc], 204, 85, 34);
            Sample("bgra4444", 3, 2, 6, 12, [0xcf, 0x25], 204, 85, 34);
            Sample("rgb565", 3, 2, 6, 12, [0, 0xf8]);
            Sample("bgr565", 3, 2, 6, 12, [31, 0]);
            Sample("rgba5551", 3, 2, 6, 12, [1, 0xf8]);
            Sample("argb1555", 3, 2, 6, 12, [0, 0xfc]);
            byte[] red = [0, 0xf8, 0, 0, 0, 0, 0, 0];
            byte[] channel = [255, 0, 0, 0, 0, 0, 0, 0];
            Sample("bc1", 12, 8, 24, 48, red);
            Sample("bc2", 12, 8, 48, 96, [255, 255, 255, 255, 255, 255, 255, 255, ..red]);
            Sample("bc3", 12, 8, 48, 96, [..channel, ..red]);
            Sample("bc4", 12, 8, 24, 48, channel);
            Sample("bc5", 12, 8, 48, 96, [..channel, 97, 0, 0, 0, 0, 0, 0, 0], 255, 97, 0);
            Sample("etc1", 12, 8, 24, 48, [0xff, 0x55, 0x11, 0, 0, 0, 0, 0], 255, 87, 19);
            byte[] pv = [0, 0, 0, 0, 0, 0xfc, 0, 0xfc];
            Sample("pvrtc1-2-rgb", 16, 8, 0, 32, pv);
            Sample("pvrtc1-2-rgba", 16, 8, 0, 32, pv);
            Sample("pvrtc1-4-rgb", 8, 8, 0, 32, pv);
            Sample("pvrtc1-4", 8, 8, 0, 32, pv);
            Sample("pvrtc2-2", 16, 8, 16, 32, pv);
            Sample("pvrtc2-4", 8, 8, 16, 32, pv);

            // Distinguish the off-diagonal words, which exchange places if
            // row-major PVRTC2 is mistaken for the native Morton layout.
            byte[] green = [0, 0, 0, 0, 0xe0, 0x83, 0xe0, 0x83];
            var words = assets.CreateAssetTexture("pvrtc2-4", [new(8, 8, 0, 32, 16)],
                (byte[])[..pv, ..green, ..pv, ..pv]);
            images.Add(words);
            device.Blt(words, 40, 40, new Rect(0, 0, 8, 8), Color.White, 0);
            expected.Add(("PVRTC2 word X", 46, 42, 0, 255, 0));
            expected.Add(("PVRTC2 word Y", 42, 46, 255, 0, 0));

            // Minifying 8x8 to 2x2 must sample level two, stored before the base.
            var mip = new byte[336];
            for (int i = 0; i < mip.Length; i += 4)
            {
                mip[i + (i < 16 ? 2 : i < 80 ? 1 : 0)] = 255;
                mip[i + 3] = 255;
            }
            var chain = assets.CreateAssetTexture("rgba8888",
                [new(8, 8, 80, 256, 32), new(4, 4, 16, 64, 16), new(2, 2, 0, 16, 8)], mip);
            images.Add(chain);
            var dest = new FRect(10, 40, 2, 2);
            device.BltStretched(chain, dest, new Rect(0, 0, 8, 8), dest, Color.White, 0, false, false);
            expected.Add(("mip", 10, 40, 0, 0, 255));

            var compressed = assets.CreateAssetTexture("bc1",
                [new(8, 8, 0, 32, 16), new(4, 4, 32, 8, 8), new(2, 2, 40, 8, 8)],
                (byte[])[..red, ..red, ..red, ..red, ..red, 0xe0, 7, 0, 0, 0, 0, 0, 0]);
            images.Add(compressed);
            dest = new FRect(20, 40, 2, 2);
            device.BltStretched(compressed, dest, new Rect(0, 0, 8, 8), dest, Color.White, 0, false, false);
            expected.Add(("bc1 mip", 20, 40, 0, 255, 0));
            using var luminance = driver.CreateImage(new ushort[] { 0xff9a }, 1, 1, PixelFormat.kPixelFormat_LA88);
            device.Blt(luminance, 30, 40, new Rect(0, 0, 1, 1), Color.White, 0);
            expected.Add(("LA88", 30, 40, 154, 154, 154));

            if (driver.GetAssetTextureMemory("pvrtc2-4") != new GxmAssetTextureMemory(2, 64, 0, 8192) ||
                driver.GetAssetTextureMemory().Count != images.Count)
                throw new Exception("GXM asset memory accounting");
            driver.EndFrame();
            driver.ReadBackBuffer(pixels);
            driver.Present();
            int[] partial = new int[4];
            driver.GetImageData(images[1], partial);
            if (partial[3] != unchecked((int)0xff1b64c9)) throw new Exception("Partial BGRA read");
            driver.GetImageData(images[2], partial);
            if (partial[3] != unchecked((int)0xff2255cc)) throw new Exception("Partial 4444 read");
            driver.GetImageData(chain, partial);
            if (partial[3] != unchecked((int)0xff0000ff)) throw new Exception("Mip read");
            int wrong = 0;
            foreach (var (name, x, y, r, g, b) in expected)
            {
                int p = pixels[y * 960 + x];
                if (Math.Abs((byte)p - r) <= 2 && Math.Abs((byte)(p >> 8) - g) <= 2 &&
                    Math.Abs((byte)(p >> 16) - b) <= 2 && (byte)(p >> 24) == 255) continue;
                Console.WriteLine($"Wrong asset {name} {p:x8}, expected {r},{g},{b}");
                wrong++;
            }
            if (wrong > 0) throw new Exception($"Wrong GXM asset pixels: {wrong}");
            Console.WriteLine($"GXM asset pixels OK {expected.Count}");
        }
        finally { foreach (var image in images) image.Dispose(); }
        if (driver.GetAssetTextureMemory() != default) throw new Exception("Leaked asset accounting");
    }
}
