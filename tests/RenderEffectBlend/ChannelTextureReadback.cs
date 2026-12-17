using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;

internal static class ChannelTextureReadback
{
    internal static void Run(RenderContext context, bool requireAll = false)
    {
        var driver = context.GraphicsDriver;
        var uploader = (IAssetTextureDriver)driver;
        bool legacyD3D = driver.RenderDevice.RenderEffectBackend is "d3d8" or "d3d9";
        foreach (string name in new[] { "bc4", "bc5", "eac-r11", "eac-rg11" })
        {
            bool dual = name is "bc5" or "eac-rg11";
            int block = dual ? 16 : 8;
            AssetMip[] mips = [
                new(8, 8, 0, 4 * block, 2 * block), new(4, 4, 4 * block, block, block),
                new(2, 2, 5 * block, block, block), new(1, 1, 6 * block, block, block)
            ];
            var expected = legacyD3D ? mips[..2] : mips;
            if (!uploader.SupportsAssetTexture(name, expected))
            {
                if (requireAll) throw new Exception($"Expected native {name} support.");
                Console.WriteLine($"SKIP {name} unavailable");
                continue;
            }
            var plan = context.Capabilities.QueryTextureFormat(name, 8, 8, mips.Length);
            if (plan != new AssetTextureSupport(legacyD3D ? FeatureSupport.Limited : FeatureSupport.Native, name, expected.Length))
                throw new Exception($"Unexpected {name} upload plan.");
            if (legacyD3D)
            {
                if (uploader.SupportsAssetTexture(name, mips)) throw new Exception($"Unsafe {name} tail mips.");
                if (context.Capabilities.QueryTextureFormat(name, 8, 8, 2) != new AssetTextureSupport(FeatureSupport.Native, name, 2) ||
                    context.Capabilities.QueryTextureFormat(name, 16, 8, 5) != new AssetTextureSupport(FeatureSupport.Limited, name, 2) ||
                    context.Capabilities.QueryTextureFormat(name, 4, 4, 3) != new AssetTextureSupport(FeatureSupport.Limited, name, 1) ||
                    context.Capabilities.QueryTextureFormat(name, 2, 2, 2).Encoding == name)
                    throw new Exception($"Incorrect {name} mip limits.");
            }

            // Selector zero chooses the first BC endpoint or an EAC value within one byte of the base.
            // Vary both block axes and both channels to expose pitch and channel-order errors.
            var data = new byte[(3 + mips.Length) * block];
            for (int i = 0; i < data.Length / block; i++)
            {
                data[i * block] = (byte)(32 + 32 * i);
                if (dual) data[i * block + 8] = (byte)(224 - 24 * i);
            }
            long previous = context.Memory.TextureBytes;
            using var texture = uploader.CreateAssetTexture(plan.Encoding, mips[..plan.Levels], data);
            long uploaded = expected.Sum(mip => (long)mip.Length);
            if (context.Memory.TextureBytes != previous + uploaded) throw new Exception($"{name} storage accounting.");
            using var target = driver.CreateRenderTarget(8, 8);
            using var scope = context.BorrowGraphics(target);
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            scope.Graphics.Clear(Color.Black);
            scope.Graphics.DrawImage(texture, 0, 0);
            driver.EndFrame();
            var pixels = new int[64];
            driver.GetImageData(target, pixels);
            for (int i = 0; i < pixels.Length; i++)
            {
                int index = ((i / 32) * 2 + i % 8 / 4) * block;
                int p = pixels[i];
                if (Math.Abs((p & 255) - data[index]) > 1 ||
                    Math.Abs(((p >> 8) & 255) - (dual ? data[index + 8] : 0)) > 1 || (p >>> 16) != 0xff00)
                    throw new Exception($"{name} texel {i} returned {p:X8}.");
            }
            if (legacyD3D)
            {
                var read = new int[64];
                driver.GetImageData(texture, read);
                if (!read.SequenceEqual(pixels)) throw new Exception($"{name} locked readback mismatch.");
                pixels[1] = unchecked((int)0xff00ff00);
                driver.SetImageData(texture, new Rect(1, 0, 1, 1), new[] { pixels[1] });
                driver.GetImageData(texture, read);
                if (!read.SequenceEqual(pixels)) throw new Exception($"{name} partial edit mismatch.");
            }
            Console.WriteLine($"PASS {name} mip upload and sampling ({plan.Levels} levels, {uploaded} bytes)");
        }
    }
}
