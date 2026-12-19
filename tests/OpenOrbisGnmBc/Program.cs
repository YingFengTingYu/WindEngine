using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine;
using WindEngine.Assets.Bundles;
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;
using WindEngine.Textures;

internal static class Program
{
    // Known blocks, in row-major order. The independent C control builds them
    // from their endpoints. Expected words are ABGR, including the four-way mean.
    private sealed record Fixture(string Name, string Hex, uint[] Colors);

    private static readonly Fixture[] Formats =
    [
        new("bc1",
            "00f8000000000000e007000000000000" +
            "1f000000000000000000ffffffffffff",
            [0xff0000ff, 0xff00ff00, 0xffff0000, 0x00000000, 0xbf404040]),
        new("bc2",
            "888888888888888800f80000000000009999999999999999e007000000000000" +
            "aaaaaaaaaaaaaaaa1f00000000000000bbbbbbbbbbbbbbbbffff000000000000",
            [0x880000ff, 0x9900ff00, 0xaaff0000, 0xbbffffff, 0xa2808080]),
        new("bc3",
            "830000000000000000f8000000000000a300000000000000e007000000000000" +
            "c3000000000000001f00000000000000e300000000000000ffff000000000000",
            [0x830000ff, 0xa300ff00, 0xc3ff0000, 0xe3ffffff, 0xb3808080]),
        new("bc4",
            "20000000000000005000000000000000" +
            "8000000000000000b000000000000000",
            [0xff000020, 0xff000050, 0xff000080, 0xff0000b0, 0xff000068]),
        new("bc5",
            "2000000000000000e0000000000000005000000000000000c000000000000000" +
            "8000000000000000a000000000000000b0000000000000008000000000000000",
            [0xff00e020, 0xff00c050, 0xff00a080, 0xff0080b0, 0xff00b068]),
        new("bc6h-ufloat",
            "c3b9d61873ae35c60000000000000000a335c69c6b8d31e70000000000000000" +
            "8331e75a63ccb9d6000000000000000003000000000000000000000000000000",
            [0xff204080, 0xff802040, 0xff408020, 0xff000000, 0xff383838]),
        new("bc7",
            "401008060302c16000000000000000004030180482c1d0680000000000000000" +
            "40180c080481e0700000000000000000400804830102f1780000000000000000",
            [0xc0806040, 0xd06040c0, 0xe0408060, 0xf0803020, 0xd8685460]),
        new("bc6h-sfloat",
            "c39873ac31e61c6b0000000000000000e31c6b8c39c71a630000000000000000" +
            "c31a63ceb1c69873000000000000000003000000000000000000000000000000",
            [0xff3f8220, 0xff203f82, 0xff82203f, 0xff000000, 0xff383838])
    ];

    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--packed"])
            {
                Packed();
                Console.WriteLine("GNM packed BC PASS 8 formats");
                return 0;
            }
            if (args is ["--limits"])
            {
                Limits();
                Console.WriteLine("GNM managed BC limits PASS 8 formats 32 samples 1 flip");
                return 0;
            }
            if (args is ["--mips"])
            {
                Mips();
                Console.WriteLine("GNM mips PASS 9 formats 70 samples 1920x1080");
                return 0;
            }
            Require(args.Length == 0, "Unexpected arguments");
            Run();
            Console.WriteLine("GNM managed BC PASS 8 formats 56 samples 1 flip");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GNM managed BC FAIL {error}");
            return 2;
        }
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
    }

    private static void Reject<T>(Action operation, string name) where T : Exception
    {
        try { operation(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Accepted {name}");
    }

    private static void Layouts(GnmGraphicsDriver driver)
    {
        var caps = driver.GetCapabilities();
        Require(((IAssetTextureDriver)driver).ConsumesUploadBeforeReturn, "Upload lifetime");
        Require(caps.QueryTextureFormat("bc6h", 4, 4) == new AssetTextureSupport(FeatureSupport.Native, "bc6h-ufloat", 1),
            "BC6H alias");
        Require(caps.QueryTextureFormat("etc1", 8, 8).Support == FeatureSupport.Emulated, "ETC1 fallback");
        Require(caps.QueryTextureFormat("bc1", 4097, 1).Support == FeatureSupport.Unsupported, "Width limit");
        var mip = new AssetMip(4, 4, 0, 8, 8);
        foreach (var bad in new[] { null, mip with { RowPitch = 7 }, mip with { Length = 7 }, mip with { Length = 9 },
            mip with { Width = 0 }, mip with { Height = 4097 }, mip with { Offset = -1 }, mip with { Offset = long.MaxValue } })
        {
            Require(!driver.SupportsAssetTexture("bc1", [bad]), "Invalid block descriptor");
            Reject<ArgumentException>(() => driver.CreateAssetTexture("bc1", [bad], new byte[16]), "invalid BC layout");
        }
        Require(driver.SupportsAssetTexture("bc1", [mip, new(2, 2, 8, 8, 8)]) &&
            !driver.SupportsAssetTexture("bc1", [mip, new(2, 2, 7, 8, 8)]) &&
            !driver.SupportsAssetTexture("bc1", [mip, new(2, 1, 8, 8, 8)]) &&
            !driver.SupportsAssetTexture("bc4-snorm", [mip]) && !driver.SupportsAssetTexture("bc1-srgb", [mip]),
            "Unsupported encodings or levels");
        Reject<ArgumentException>(() => driver.CreateAssetTexture("bc1", [mip with { Offset = 1 }], new byte[8]),
            "truncated upload");
        using var image = driver.CreateAssetTexture("bc1", [mip], new byte[8]);
        Reject<NotSupportedException>(() => driver.SetImageData(image, new int[16]), "BC write");
        Reject<NotSupportedException>(() => driver.GetImageData(image, new int[16]), "BC read");
        Reject<ArgumentException>(() => driver.RenderDevice.BindTargets(new RenderTargetBinding(image)), "BC target");

        var rgba = new byte[27];
        rgba.AsSpan(23).Fill(255);
        using var plain = driver.CreateAssetTexture("rgba8888", [new(3, 2, 3, 24, 12)], rgba);
        Array.Clear(rgba);
        int[] result = new int[6];
        driver.GetImageData(plain, result);
        Require(result[0] == 0 && result[5] == -1, "RGBA rows");
        Console.WriteLine("GNM managed BC layout, access restrictions and RGBA upload passed");
    }

    private static void MountTextures(ResourceManager manager)
    {
        // Exercise the normal bundle reader, image loader and mip planner. Place
        // a smaller mip first on disk to catch uploads that ignore the base offset.
        using var data = new MemoryStream();
        var blobs = new List<AssetBlob>();
        var records = new List<AssetRecord>();
        foreach (var sample in Formats)
        {
            var blocks = Convert.FromHexString(sample.Hex);
            int size = blocks.Length / 4;
            var content = new byte[size + blocks.Length];
            blocks.AsSpan(3 * size, size).CopyTo(content);
            blocks.CopyTo(content, size);
            var name = Convert.ToHexStringLower(SHA256.HashData(content));
            blobs.Add(new(name, data.Position, content.Length, content.Length, false));
            data.Write(content);
            var texture = new AssetTextureInfo(sample.Name, "premultiplied", "linear",
                [new(5, 7, size, blocks.Length, 2 * size), new(2, 3, 0, size, size)]);
            records.Add(new(sample.Name, "textures", "wind.image", 1, "pages", "pages", name, null, [], texture));
        }
        using var stream = new MemoryStream();
        AssetBundle.WriteHeader(stream, blobs.ToArray());
        data.WriteTo(stream);
        var bundle = stream.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bundle));
        var catalog = AssetMetadata.WriteCatalog(new(1, "probe", ["pages"],
            [new("pages", hash, bundle.Length, [])], records.ToArray()));
        manager.MountAssetCatalog("probe", "probe.catalog", new LooseAssetStorage(name =>
            new MemoryStream(name switch
            {
                "probe.catalog" => catalog,
                _ when name == hash + ".bundle" => bundle,
                _ => throw new FileNotFoundException(name)
            }, writable: false)));
    }

    private static void Quad(RenderDevice device, Image image, int x, int y, bool linear, float? u = null, float? v = null)
    {
        Span<TriVertex> vertices = stackalloc TriVertex[4]
        {
            new(x, y, u ?? 0, v ?? 0), new(x + 200, y, u ?? 1, v ?? 0),
            new(x, y + 70, u ?? 0, v ?? 1), new(x + 200, y + 70, u ?? 1, v ?? 1)
        };
        // Replace matches WIND_GNM_COPY, so decoded alpha is directly observable.
        device.BltTexturedQuad(image, vertices, new FRect(x, y, 200, 70), Color.White, -1, 0, 0, linear);
    }

    private static DeviceImage Upload(GnmGraphicsDriver driver, string name, int width, int height,
        int expectedStorage, ReadOnlySpan<byte> lastBlock)
    {
        int pitch = ((width + 3) / 4) * lastBlock.Length;
        int length = pitch * ((height + 3) / 4);
        // Unaligned source. Only the last block has data.
        var bytes = new byte[length + 3];
        lastBlock.CopyTo(bytes.AsSpan(bytes.Length - lastBlock.Length));
        var mips = new[] { new AssetMip(width, height, 3, length, pitch) };
        Require(driver.SupportsAssetTexture(name, mips), $"Rejected {name}");
        long start = driver.Context.Memory.TextureBytes;
        var image = driver.CreateAssetTexture(name, mips, bytes);
        Array.Clear(bytes);
        Require(driver.Context.Memory.TextureBytes - start == expectedStorage, $"Storage {name} {width}x{height}");
        return image;
    }

    private static void Packed()
    {
        using var driver = new GnmGraphicsDriver();
        using var context = new RenderContext(driver);
        using var manager = new ResourceManager();
        manager.Register(new ImageResourceLoader(context));
        var package = manager.MountAssetCatalog("packed", "Textures.catalog", new LooseAssetStorage("/app0/wind-assets"));
        Require(package.Catalog.Resources.Length == Formats.Length, "Packed resource count");
        var device = driver.RenderDevice;
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        device.Clear(new Color(8, 16, 32));
        for (int i = 0; i < Formats.Length; i++)
        {
            string name = Formats[i].Name;
            string id = name.Replace('-', '_');
            var texture = package.Catalog.Resources.Single(item => item.Id == id).Texture;
            Require(texture.Encoding == name && texture.Mips.Length == 4 && texture.Mips[0].Width == 8 &&
                texture.Mips[0].Height == 8 && texture.Mips[3].Width == 1, $"Packed layout {name}");
            using var lease = manager.Get<Image>(new("packed", id)).Load();
            Reject<NotSupportedException>(() => driver.GetImageData(lease.Value, new int[64]), $"Expanded {name}");
            Quad(device, lease.Value, 16, 10 + i * 88, false);
        }
        driver.EndFrame();
        var pixels = new int[driver.BackBufferWidth * driver.BackBufferHeight];
        driver.ReadBackBuffer(pixels);
        for (int i = 0; i < Formats.Length; i++)
        {
            string name = Formats[i].Name;
            uint actual = (uint)pixels[116 + (45 + i * 88) * driver.BackBufferWidth];
            // BC6H fixtures have RGB=(+/-0.25, 2, 0.5). The output attachment clamps to [0, 1].
            uint expected = name switch
            {
                "bc4" => 0xff0000ff,
                "bc5" => 0xff00ffff,
                "bc6h-ufloat" => 0xff80ff40,
                "bc6h-sfloat" => 0xff80ff00,
                _ => 0xffffffff
            };
            Console.WriteLine($"GNM packed BC {name} mips=4 expected={expected:x8} actual={actual:x8}");
            int tolerance = name.StartsWith("bc6h-", StringComparison.Ordinal) ? 4 : 1;
            for (int shift = 0; shift < 32; shift += 8)
                Require(Math.Abs((byte)(actual >> shift) - (byte)(expected >> shift)) <= tolerance, $"Packed pixel {name}");
        }
        driver.Present();
    }

    private static void Mips()
    {
        Reject<ArgumentException>(() => new GnmGraphicsDriver(1920, 720), "mixed resolution");
        using var driver = new GnmGraphicsDriver(1920, 1080);
        Require(driver.DisplayWidth == 1920 && driver.DisplayHeight == 1080 &&
            driver.BackBufferWidth == 1920 && driver.BackBufferHeight == 1080 &&
            driver.PreferredBackBufferWidth == 1920 && driver.PreferredBackBufferHeight == 1080, "VideoOut dimensions");
        using var context = new RenderContext(driver);
        var device = driver.RenderDevice;
        var caps = driver.GetCapabilities();
        var screen = new FRect(0, 0, 1920, 1080);
        Fixture[] samples = [new("rgba8888", "ff0000ff00ff00ff0000ffffffffffff",
            [0xff0000ff, 0xff00ff00, 0xffff0000, 0xffffffff]), .. Formats];
        void Draw(Image image, int x, int y, int w, int h, float u, float v, FRect clip, bool linear = false)
        {
            Span<TriVertex> vertices = stackalloc TriVertex[4]
            {
                new(x, y, 0, 0), new(x + w, y, u, 0), new(x, y + h, 0, v), new(x + w, y + h, u, v)
            };
            device.BltTexturedQuad(image, vertices, clip, Color.White, -1, 0, 0, linear);
        }

        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Scissor, null);
        device.Clear(new Color(8, 16, 32));
        long baseline = context.Memory.TextureBytes;
        var images = new DeviceImage[samples.Length];
        for (int f = 0; f < samples.Length; ++f)
        {
            var format = samples[f];
            var blocks = Convert.FromHexString(format.Hex);
            int unit = blocks.Length / 4, dim = f == 0 ? 1 : 4;
            Require(caps.QueryTextureFormat(format.Name, 67, 33, 7) ==
                new AssetTextureSupport(FeatureSupport.Native, format.Name, 7), $"Mip capability {format.Name}");
            Require(caps.QueryTextureFormat(format.Name, 4096, 1, 13).Levels == 13, "Max mip count");
            var levels = new AssetMip[7];
            var data = new byte[16384];
            int offset = 3;
            for (int i = levels.Length - 1; i >= 0; --i)
            {
                int width = 67 >> i, height = Math.Max(1, 33 >> i);
                int pitch = ((width + dim - 1) / dim) * unit;
                int length = pitch * ((height + dim - 1) / dim);
                levels[i] = new(width, height, offset, length, pitch);
                for (int n = 0; n < length; n += unit)
                    blocks.AsSpan((i % 4) * unit, unit).CopyTo(data.AsSpan(offset + n));
                offset += length;
            }
            Reject<ArgumentException>(() => driver.CreateAssetTexture(format.Name, levels, data.AsMemory(0, offset - 1)),
                "truncated mip chain");
            long start = context.Memory.TextureBytes;
            images[f] = driver.CreateAssetTexture(format.Name, levels, data.AsMemory(0, offset));
            Array.Clear(data);
            Require(context.Memory.TextureBytes - start == (f == 0 ? 49152 : 16384), "Padded mip storage");
            Reject<NotSupportedException>(() => driver.GetImageData(images[f], new int[67 * 33]), "mutable mip chain");
            for (int i = 0; i < levels.Length; ++i)
                Draw(images[f], 32 + 196 * i, 20 + 108 * f, 128, 80, (128 << i) / 67f, (80 << i) / 33f, screen);
        }
        Draw(images[0], 1430, 20, 100, 80, 141.421356f / 67, 0, screen, true);
        Draw(images[0], 1536, 864, 384, 216, 1, 1, new FRect(1600, 900, 110, 87));
        Draw(images[0], 1880, 1040, 40, 40, 80f / 67, 80f / 33, screen);
        driver.EndFrame();
        var pixels = new int[1920 * 1080];
        driver.ReadBackBuffer(pixels);
        void Pixel(string name, int x, int y, uint expected)
        {
            uint actual = (uint)pixels[x + 1920 * y];
            Console.WriteLine($"GNM BC {name} x={x} y={y} expected={expected:x8} actual={actual:x8}");
            Require(actual == expected, $"Pixel {name}");
        }
        for (int f = 0; f < samples.Length; ++f)
            for (int i = 0; i < 7; ++i)
                Pixel($"{samples[f].Name} mip{i}", 96 + 196 * i, 60 + 108 * f, samples[f].Colors[i % 4]);
        uint tri = (uint)pixels[60 * 1920 + 1480];
        Console.WriteLine($"GNM trilinear actual={tri:x8}");
        Require((tri >> 16) == 0xff00 && Math.Abs((byte)tri - 128) <= 4 &&
            Math.Abs((byte)(tri >> 8) - 128) <= 4, "Trilinear blend");
        Pixel("rgba8888 inside", 1600, 900, 0xff0000ff);
        Pixel("rgba8888 inside", 1709, 986, 0xff0000ff);
        Pixel("rgba8888 outside", 1599, 900, 0xff201008);
        Pixel("rgba8888 outside", 1710, 986, 0xff201008);
        Pixel("rgba8888 outside", 1709, 987, 0xff201008);
        Pixel("rgba8888 reset", 1919, 1079, 0xff00ff00);
        File.WriteAllBytes("/data/gnm-mips.rgba", MemoryMarshal.AsBytes(pixels.AsSpan()));
        driver.Present();
        foreach (var image in images) image.Dispose();
        Require(context.Memory.TextureBytes == baseline, "Leaked mip storage");
    }

    private static void Limits()
    {
        // Expected allocation in 16 KiB pages, independently tabulated by block size.
        (int Width, int Height, int Pages8, int Pages16)[] cases =
            [(4096, 1, 1, 1), (1, 4096, 4, 8), (2947, 1025, 97, 193), (4096, 4096, 512, 1024)];
        using var driver = new GnmGraphicsDriver();
        using var context = new RenderContext(driver);
        var device = driver.RenderDevice;
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        device.Clear(new Color(8, 16, 32));
        long baseline = context.Memory.TextureBytes;
        for (int i = 0; i < Formats.Length; i++)
        {
            var sample = Formats[i];
            var blocks = Convert.FromHexString(sample.Hex);
            int size = blocks.Length / 4;
            for (int j = 0; j < cases.Length; j++)
            {
                var (width, height, pages8, pages16) = cases[j];
                int storage = (size == 8 ? pages8 : pages16) * 16384;
                using var image = Upload(driver, sample.Name, width, height, storage, blocks.AsSpan(j % 3 * size, size));
                GC.Collect();
                Quad(device, image, 16 + j * 224, 10 + i * 88, false, (width - .5f) / width, (height - .5f) / height);
            }
            Require(context.Memory.TextureBytes == baseline, $"Leaked texture memory {sample.Name}");
        }
        driver.EndFrame();
        var pixels = new int[driver.BackBufferWidth * driver.BackBufferHeight];
        driver.ReadBackBuffer(pixels);
        for (int i = 0; i < Formats.Length; i++)
        {
            var sample = Formats[i];
            for (int j = 0; j < cases.Length; j++)
            {
                uint actual = (uint)pixels[116 + j * 224 + (45 + i * 88) * driver.BackBufferWidth];
                uint expected = sample.Colors[j % 3];
                string label = $"{sample.Name} {cases[j].Width}x{cases[j].Height}";
                Console.WriteLine($"GNM BC last block {label} expected={expected:x8} actual={actual:x8}");
                Require(actual == expected, $"Last block {label}");
            }
        }
        driver.Present();
    }

    private static void Run()
    {
        using var driver = new GnmGraphicsDriver();
        using var context = new RenderContext(driver);
        var device = driver.RenderDevice;
        Layouts(driver);
        var caps = driver.GetCapabilities();
        using var manager = new ResourceManager();
        manager.Register(new ImageResourceLoader(context));
        MountTextures(manager);
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        device.Clear(new Color(8, 16, 32));
        long baseline = context.Memory.TextureBytes;

        for (int i = 0; i < Formats.Length; ++i)
        {
            var sample = Formats[i];
            string name = sample.Name;
            var blocks = Convert.FromHexString(sample.Hex);
            int size = blocks.Length / 4;
            Require(caps.QueryTextureFormat(name, 5, 7) == new AssetTextureSupport(FeatureSupport.Native, name, 1), name);
            Require(caps.QueryTextureFormat(name, 5, 7, 2) ==
                new AssetTextureSupport(FeatureSupport.Native, name, 2), $"Mip selection {name}");

            long before = context.Memory.TextureBytes;
            using var lease = manager.Get<Image>(new("probe", name)).Load();
            var main = lease.Value;
            Require(context.Memory.TextureBytes - before == 16384, $"Asset allocation {name}");
            Reject<NotSupportedException>(() => driver.GetImageData(main, new int[35]), $"Expanded asset {name}");
            using var tiny = Upload(driver, name, 1, 1, 16384, blocks.AsSpan(0, size));
            int storage = size == 8 ? 49152 : 81920;
            using var padded = Upload(driver, name, 257, 131, storage, blocks.AsSpan(2 * size, size));
            Console.WriteLine($"GNM managed BC {name} bundle=5x7 levels=2 upload=2 paddedBytes={storage}");
            int y = 10 + i * 88;
            Quad(device, main, 16, y, false);
            Quad(device, main, 240, y, true, 4f / 5, 4f / 7);
            Quad(device, tiny, 464, y, true);
            Quad(device, padded, 688, y, false, 256.5f / 257, 130.5f / 131);
        }
        driver.EndFrame();
        Console.WriteLine("GNM managed BC loaded 8 reverse-order mip chains");
        var pixels = new int[driver.BackBufferWidth * driver.BackBufferHeight];
        driver.ReadBackBuffer(pixels);
        for (int i = 0; i < Formats.Length; ++i)
        {
            var sample = Formats[i];
            int y = 10 + i * 88;
            void Pixel(string label, int x, int row, int index)
            {
                uint expected = sample.Colors[index];
                uint actual = (uint)pixels[x + row * driver.BackBufferWidth];
                Console.WriteLine($"GNM BC {sample.Name} {label} x={x} y={row} expected={expected:x8} actual={actual:x8}");
                for (int shift = 0; shift < 32; shift += 8)
                    Require(Math.Abs((byte)(actual >> shift) - (byte)(expected >> shift)) <= 1, $"Pixel {sample.Name} {label}");
            }
            Pixel("top-left", 20, y + 1, 0);
            Pixel("top-right", 213, y + 1, 1);
            Pixel("bottom-left", 20, y + 68, 2);
            Pixel("bottom-right", 213, y + 68, 3);
            Pixel("linear", 300, y + 40, 4);
            Pixel("tiny", 580, y + 30, 0);
            Pixel("padded", 800, y + 40, 2);
        }
        File.WriteAllBytes("/data/gnm-managed-bc.rgba", MemoryMarshal.AsBytes(pixels.AsSpan()));
        driver.Present();
        Require(context.Memory.TextureBytes == baseline, "Leaked texture memory");
    }
}
