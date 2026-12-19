using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;

internal static class TextureReadback
{
    internal static void Run(RenderContext context)
    {
        var driver = context.GraphicsDriver;
        var uploader = (IAssetTextureDriver)driver;
        ChannelTextureReadback.Run(context);
        // Basis Universal 1.0.0 fixtures: 8x4 opaque red/blue halves, clamp mip chain, quality 75.
        foreach (string fixture in new[] { "Etc1S.ktx2", "UastcLdr4x4.ktx2" })
        {
            using var stream = typeof(TextureReadback).Assembly.GetManifestResourceStream(fixture)!;
            byte[] bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
#if VISIONOS || IOS
            // Apple1 lacks ASTC. BC support varies between devices and simulators.
            string[] targets = ["etc2-rgba"];
            if (context.Capabilities.QueryTextureFormat("astc4x4", 8, 4, 4).Support == FeatureSupport.Native)
                targets = [.. targets, "astc4x4"];
            var (_, bcMips) = AssetBasisTexture.Transcode(bytes, "bc1", opaque: true);
            if (uploader.SupportsAssetTexture("bc1", bcMips)) targets = [.. targets, "bc1", "bc3"];
#elif SDL3
            string[] targets = ["bc1", "bc3", "astc4x4"];
            targets = targets.Where(name => context.Capabilities.QueryTextureFormat(name, 8, 4, 4).Support == FeatureSupport.Native).ToArray();
            if (targets.Length == 0) throw new Exception("Expected BC or ASTC support on the SDL GPU device.");
#else
            string[] targets = ["bc1", "bc3"];
#endif
            if (context.Capabilities.QueryTextureFormat("etc2-rgb", 8, 4, 4).Support == FeatureSupport.Native)
                targets = [.. targets, "etc1"];
            foreach (string target in targets)
            {
                var (blocks, mips) = AssetBasisTexture.Transcode(bytes, target, opaque: true);
                if (mips.Length != 4 || !uploader.SupportsAssetTexture(target, mips))
                    throw new Exception($"Expected a native {target} mip chain.");
                long previousBytes = context.Memory.TextureBytes;
                using var texture = uploader.CreateAssetTexture(target, mips, blocks);
                if (context.Memory.TextureBytes != previousBytes + mips.Sum(level => (long)level.Length))
                    throw new Exception("Compressed mip chain accounting mismatch.");
                using var output = driver.CreateRenderTarget(8, 4);
                using var scope = context.BorrowGraphics(output);
                var graphics = scope.Graphics;
                driver.BeginFrame((int)DrawMode.Normal, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                graphics.Clear(new Color(0, 255, 0));
                graphics.DrawImage(texture, new Rect(0, 0, 8, 4), new Rect(0, 0, 8, 4));
                driver.EndFrame();
                var pixels = new int[32];
                driver.GetImageData(output, pixels);
                Check(pixels, fixture, target);
#if WINDOWS || SDL3
#if WINDOWS
                if (driver is WindEngine.Graphics.Direct3D9.D3D9GraphicsDriver or WindEngine.Graphics.Direct3D8.D3D8GraphicsDriver)
#endif
                {
                    // A direct read must return decoded pixels without replacing the mip chain.
                    driver.GetImageData(texture, pixels);
                    Check(pixels, fixture, target);
                    if (context.Memory.TextureBytes != previousBytes + mips.Sum(level => (long)level.Length))
                        throw new Exception("Reading a compressed texture replaced its storage.");
                    var prefix = new int[6];
                    driver.GetImageData(texture, prefix);
                    if (!prefix.AsSpan().SequenceEqual(pixels.AsSpan(0, 6)))
                        throw new Exception("Partial readback changed the pixel order.");

                    // A partial edit promotes the compressed texture. Untouched texels must survive.
                    int[] edited = new int[32];
                    pixels[1] = unchecked((int)0xff00ff00);
                    driver.SetImageData(texture, new Rect(1, 0, 1, 1), new[] { pixels[1] });
                    driver.GetImageData(texture, edited);
                    if (!pixels.AsSpan().SequenceEqual(edited))
                        throw new Exception("Texture promotion changed pixels outside the edit.");
                }
#endif
                Console.WriteLine($"PASS {fixture} -> {target}, native upload and readback");
            }
        }
    }

    private static void Check(int[] pixels, string fixture, string target)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            int r = pixels[i] & 255, g = (pixels[i] >> 8) & 255, b = (pixels[i] >> 16) & 255;
            if (i % 8 >= 4) (r, b) = (b, r);
            if (r < 220 || g > 35 || b > 35 || (pixels[i] >>> 24) != 255)
                throw new Exception($"{fixture} -> {target} texel {i} returned {pixels[i]:X8}.");
        }
    }
}
