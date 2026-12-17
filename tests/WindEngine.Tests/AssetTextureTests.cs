using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Assets.Bundles;
using WindEngine.Resources.Loaders;
using WindEngine.App;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Assets;
using WindEngine.Resources;
using WindEngine.Textures;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Conversion;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Pixels;
using WindEngine.Textures.Upload;
using WindEngine.Textures.Basis;
using WindEngine.Build;
using System.Text.Json;

internal static class AssetTextureTests
{
    internal static void Codecs()
    {
        const int sourceSize = 32;
        byte[] rgba = new byte[sourceSize * sourceSize * 4];
        for (int i = 0; i < sourceSize * sourceSize; i++)
        {
            rgba[4*i] = 68;
            rgba[4*i+1] = 119;
            rgba[4*i+2] = 170;
            rgba[4*i+3] = 255;
        }
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var doc = JsonDocument.Parse("""{"package":"demo"}""");
            using var builder = new AssetBundleBuilder(doc.RootElement);
            foreach (string encoding in new[] {"rgba8888","rgba4444","rgb565","bc1","bc3","bc7","etc1","etc2-rgba","astc4x4","astc6x6","pvrtc1-4","uastc","etc1s"})
            {
                var asset = BundleImageCompiler.Encode(encoding,"images",sourceSize,sourceSize,rgba,encoding,null);
                builder.Add(asset);
            }
            VerifyExtendedFormats(dir.FullName);
            VerifyHdrSources(dir.FullName);
            VerifyPaddedImage(dir.FullName);
            if (!PixelConverter.ExpandPackedPixels([0xf801, 0x003e], 2, 1, PixelFormat.kPixelFormat_RGBA5551)
                .AsSpan().SequenceEqual(new byte[] {255,0,0,255,0,0,255,0}))
                throw new Exception("Mutable packed images must preserve RGBA5551 colour and alpha.");
            VerifyTransparency();
            VerifyUploadBuffers();
            VerifyPartialMipUpload();
            VerifyCacheReads(dir.FullName);
            VerifyBasisMipChains();
            var large = new byte[256 * 256 * 4];
            for (int i = 0; i < 3; i++)
            {
                Array.Fill(large, (byte)(60 + i));
                builder.Add(BundleImageCompiler.Encode("Page" + i, "preload", 256, 256, large, "rgba8888", null));
            }
            // More than one physical page, with a real neighbouring pixel in both seam gutters.
            var tga = new byte[18+4100*3];
            tga[2]=2; tga[12]=4; tga[13]=16; tga[14]=1; tga[16]=24; tga[17]=32;
            for (int x=0; x<4100; x++) tga[18+x*3+2]=(byte)(x%251);
            string source = Path.Combine(dir.FullName,"wide.tga");
            File.WriteAllBytes(source,tga);
            var parts = TiledImageCompiler.Compile(new("Scenery","images",source,new Dictionary<string,string>()),"rgba8888").ToArray();
            if (parts.Length != 3 || parts[0].Image.Mips[0].Width != 4096 || parts[1].Image.Mips[0].Width != 8 ||
                parts[0].Data.Span[4095*4] != 4094%251 || parts[1].Data.Span[0] != 4093%251)
                throw new Exception("Tiled image seams did not preserve neighbouring source pixels.");
            var low = TiledImageCompiler.Compile(new("Scenery","images",source,new Dictionary<string,string>()),"rgba8888", 2048).ToArray();
            if (low.Length != 4 || low.Take(3).Any(tile => tile.Image.Mips[0].Width > 2048))
                throw new Exception("Tiled scenery exceeded the target profile.");
            var flat = BundleImageCompiler.Encode("flat","images",sourceSize,sourceSize,rgba,"etc1s",null);
            for (int i=0; i < rgba.Length; i+=4) rgba[i] = (byte)(i/4 % 251);
            var varied = BundleImageCompiler.Encode("varied","images",sourceSize,sourceSize,rgba,"etc1s",null);
            if (varied.Image.Mips[0].Length == flat.Image.Mips[0].Length) throw new Exception("Expected variable BasisLZ slice lengths.");
            builder.Write(Path.Combine(dir.FullName,"demo.catalog"));
            using var package = new AssetPackage("demo","demo.catalog",new LooseAssetStorage(dir.FullName));
            var oversized = new AssetTextureInfo("rgba8888", "premultiplied", "linear", [new(2049,1,0,8196,8196)]);
            try
            {
                TextureUploadPlanner.PlanForDevice(new PixelUpload(null, "rgba8888", 2048), oversized, 8196);
                throw new Exception("An invalid physical size reached the upload plan.");
            }
            catch (NotSupportedException error) when (error.Message.Contains("2048x2048")) { }
            VerifySharedPreparation(dir.FullName);
            VerifyCancelledWorkerUnmount(dir.FullName);
            using var headless = new HeadlessGraphicsDriver(new TestHost());
            using (var manager = new ResourceManager())
            using (var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost())))
            {
                manager.Register(new ImageResourceLoader(render));
                manager.MountAssetCatalog("demo", "demo.catalog", new LooseAssetStorage(dir.FullName));
                var page = manager.Get<Image>(new("demo", "Page0"));
                using (var loop = new AppLoop())
                using (loop.Enter())
                using (var cancel = new CancellationTokenSource())
                {
                    var loading = page.LoadAsync();
                    var concurrent = page.LoadAsync();
                    var cancelled = page.LoadAsync(cancel.Token);
                    cancel.Cancel();
                    var timeout = System.Diagnostics.Stopwatch.StartNew();
                    while (!(loading.IsCompleted && concurrent.IsCompleted && cancelled.IsCompleted))
                    {
                        if (timeout.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("Asynchronous texture load stalled.");
                        loop.Pump();
                        Thread.Yield();
                    }
                    using var first = loading.GetAwaiter().GetResult();
                    using var second = concurrent.GetAwaiter().GetResult();
                    if (!ReferenceEquals(first.Value, second.Value) || !cancelled.IsCanceled)
                        throw new Exception("Async loading failed to share leases or cancel.");
                }
                using (var active = page.BeginPreload())
                {
                    manager.BackgroundPreparation = false;
                    if (!active.Advance(TimeSpan.FromSeconds(5)))
                        throw new Exception("Changing the policy stalled a preload already created with workers.");
                }
                manager.BackgroundPreparation = true;
                using (var cancelled = page.BeginGroupPreload()) cancelled.Advance(TimeSpan.Zero);
                using var group = page.BeginGroupPreload();
                if (!group.Advance(TimeSpan.FromSeconds(10))) throw new Exception("Texture workers did not finish.");
                for (int i = 0; i < 3; i++)
                {
                    using var loaded = manager.Get<Image>(new("demo", "Page" + i)).Load();
                    var values = new int[256 * 256];
                    render.GraphicsDriver.GetImageData(loaded.Value, values);
                    if ((values[0] & 255) != 60 + i) throw new Exception("Texture buffer reused before upload.");
                }
            }
            using (var compressed = new AssetImage(headless.CreateImage(4, 4), 4, 4,
                (_, _) => throw new Exception("Compressed asset reopened for pixel access."), compressed: true))
            {
                try { headless.GetImageData(compressed, new int[16]); throw new Exception("Compressed readback accepted."); }
                catch (NotSupportedException) { }
            }
            var capture = new BlockUpload(headless);
            string cachePath = Path.Combine(dir.FullName, "converted");
            foreach (var descriptor in package.Descriptors)
            {
                if (descriptor.Group == "preload") continue;
                using var payload = package.Acquire(descriptor);
                var sourceInfo = package.Describe(descriptor, out var info);
                var mip = info.Mips.Single();
                int size = info.Encoding == "astc6x6" ? 36 : sourceSize;
                if (mip.Width != size || mip.Height != size || mip.Length <= 0) throw new Exception("Missing bundle mip layout.");
                byte[] pixels = new byte[size*size*4];
                TextureDecoder.Decode(info.Encoding, payload.Bytes.Span,mip,0,pixels);
                if (Math.Abs(pixels[0]-68)>15 || Math.Abs(pixels[1]-119)>15 || Math.Abs(pixels[2]-170)>15 || pixels[3] < 240)
                    throw new Exception($"Incorrect {info.Encoding} RGBA8 output: {Convert.ToHexString(pixels.AsSpan(0,4))}");
                if (info.Encoding is "etc1s" or "uastc")
                {
                    foreach (var encoding in (info.Encoding == "etc1s" ? new[] { "etc1", "etc2-rgba", "bc3" } : new[] { "astc4x4", "bc7", "etc2-rgba", "bc3", "etc1" }))
                    {
                        var backend = new PixelUpload(headless, encoding);
                        var plan = TextureUploadPlanner.PlanForDevice(backend, info, payload.Bytes.Length);
                        var prepared = TextureFixture.Prepare(plan, payload, new TextureConversionCache(cachePath));
                        if (prepared.Encoding != encoding) throw new Exception("Missing opaque Basis target " + encoding);
                        var decoded = new byte[size*size*4];
                        TextureDecoder.Decode(encoding, prepared.Data.Span, prepared.Levels[0], 0, decoded);
                        if (Math.Abs(decoded[0]-68) > 16 || Math.Abs(decoded[2]-170) > 16 || decoded[3] != 255)
                            throw new Exception("Incorrect opaque Basis blocks for " + encoding);
                    }
                    var blockCache = new TextureConversionCache(cachePath);
                    capture.Expected = info.Encoding == "uastc" ? "etc1" : "bc3";
                    var blockPlan = TextureUploadPlanner.PlanForDevice(capture, info, payload.Bytes.Length);
                    var result = TextureFixture.Prepare(blockPlan, payload, blockCache);
                    using var blockBuffers = new AssetDecodeBuffers();
                    var sourceBlob = new AssetBlob(sourceInfo.Hash, 0, payload.Bytes.Length, payload.Bytes.Length, false);
                    using var fromDisk = TextureConverter.Read(blockPlan, blockCache, sourceBlob, (borrow, size) => blockBuffers.Read(Stream.Null, sourceBlob, borrow, size), false);
                    if (!result.Data.Span.SequenceEqual(fromDisk.Bytes.Span)) throw new Exception("Basis cache changed the GPU blocks.");
                    using var gpu = capture.CreateAssetTexture(result.Encoding,result.Levels,result.Data);
                    if (capture.Encoding != capture.Expected || Math.Abs(capture.Red-68) > 16) throw new Exception("Incorrect GPU transcode.");
                }
                if (info.Encoding is not ("rgba8888" or "rgba4444" or "rgb565"))
                {
                    var plan = TextureUploadPlanner.PlanForDevice(new PixelUpload(headless, "rgba4444"), info, payload.Bytes.Length);
                    var cache = new TextureConversionCache(cachePath);
                    var first = TextureFixture.Prepare(plan, payload, cache);
                    if (first.Encoding != "rgba8888" || first.Native || first.Data.Length != size*size*4 || !first.Data.Span.SequenceEqual(pixels))
                        throw new Exception("Software fallback must cache exact RGBA8 bytes even when the backend only advertises packed 4444.");
                    var repeat = TextureFixture.Prepare(plan, payload, cache);
                    if (first.Data.Equals(repeat.Data) || !first.Data.Span.SequenceEqual(repeat.Data.Span)) throw new Exception("Disk reads must have independent upload storage.");
                    var disk = TextureFixture.Prepare(plan, payload, new TextureConversionCache(cachePath));
                    if (!disk.Data.Span.SequenceEqual(first.Data.Span)) throw new Exception("Incorrect disk conversion.");
                    var key = TextureConversionCache.Key(sourceInfo.Hash, info, first.Encoding, first.Levels.Length);
                    var path = Path.Combine(cachePath, key + ".tex");
                    var damaged = File.ReadAllBytes(path);
                    damaged[0] ^= 0xff;
                    File.WriteAllBytes(path, damaged);
                    var repaired = TextureFixture.Prepare(plan, payload, new TextureConversionCache(cachePath));
                    if (!repaired.Data.Span.SequenceEqual(first.Data.Span))
                        throw new Exception($"Corrupt {info.Encoding} cache changed decoded pixels.");
                    if (!File.ReadAllBytes(path).AsSpan(0, first.Data.Length).SequenceEqual(first.Data.Span))
                        throw new Exception($"Corrupt {info.Encoding} cache was not repaired on disk.");
                    if (info.Encoding == "bc3")
                    {
                        File.Delete(path);
                        var driver = new PixelUpload(headless, "rgba8888");
                        var rgbaPlan = TextureUploadPlanner.PlanForDevice(driver, info, payload.Bytes.Length);
                        var blob = new AssetBlob(sourceInfo.Hash, 0, payload.Bytes.Length, payload.Bytes.Length, false);
                        using var reader = new AssetDecodeBuffers();
                        using var cold = TextureConverter.Read(rgbaPlan, cache, blob, (borrow, capacity) => reader.Read(new MemoryStream(payload.Bytes.ToArray()), blob, borrow, capacity), false);
                        using var warm = TextureConverter.Read(rgbaPlan, cache, blob, (borrow, capacity) => reader.Read(Stream.Null, blob, borrow, capacity), false);
                        using var image = TextureUploader.UploadNative(driver, rgbaPlan.Prepared(warm.Bytes));
                        if (driver.Last.Length != size * size * 4 || !cold.Bytes.Span.SequenceEqual(driver.Last.Span)
                            || !first.Data.Span.SequenceEqual(File.ReadAllBytes(path).AsSpan(0, size * size * 4)))
                            throw new Exception("BC3 fallback on an RGBA8-only GPU must reuse canonical RGBA8 on disk.");
                    }
                }
            }
        }
        finally { dir.Delete(true); }
    }

    private static void VerifyExtendedFormats(string directory)
    {
        string[] footprints = ["4x4","5x4","5x5","6x5","6x6","8x5","8x6","8x8","10x5","10x6","10x8","10x10","12x10","12x12"];
        string[] formats = ["rgba5551","etc2-rgb","etc2-rgba1","bc2","bc6h","bc6h-sfloat",
            "atc-rgb","atc-rgba-explicit","atc-rgba-interpolated","pvrtc1-2-rgb","pvrtc1-2-rgba",
            "pvrtc1-4-rgb","pvrtc1-4-rgba","pvrtc2-2","pvrtc2-4",
            .. footprints.Select(f => "astc" + f), .. footprints.Select(f => "astc" + f + "-hdr")];
        const int width = 19, height = 11;
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 68; pixels[i+1] = 119; pixels[i+2] = 170; pixels[i+3] = 255;
        }
        using var headless = new HeadlessGraphicsDriver(new TestHost());
        var cache = new TextureConversionCache(directory);
        foreach (string name in formats)
        {
            var asset = BundleImageCompiler.Encode(name, "textures", width, height, pixels, name, new Dictionary<string,string> { ["mipmaps"] = "true" });
            var encoding = asset.Image.Encoding;
            var mips = asset.Image.Mips.Select(m => new AssetMip(m.Width,m.Height,m.Offset,m.Length,m.RowPitch)).ToArray();
            var info = new AssetTextureInfo(encoding, "premultiplied", "linear", mips);
            using var payload = new ResourcePayload(asset.Data.ToArray());
            var direct = TextureUploadPlanner.PlanForDevice(new PixelUpload(headless, encoding), info, asset.Data.Length);
            if (direct.CacheEncoding != null || direct.UploadEncoding != encoding || mips[^1].Width != 1 || mips[^1].Height != 1)
                throw new Exception("Invalid native mip chain for " + name);
            var format = TextureFormatInfo.Get(encoding);
            int w = TextureFormatInfo.IsPvrtc1(encoding) ? 32 : (width+format.BlockWidth-1)/format.BlockWidth*format.BlockWidth;
            int h = TextureFormatInfo.IsPvrtc1(encoding) ? 16 : (height+format.BlockHeight-1)/format.BlockHeight*format.BlockHeight;
            if (mips[0].Width != w || mips[0].Height != h) throw new Exception("Wrong storage dimensions for " + name);
            var fallback = TextureUploadPlanner.PlanForDevice(new PixelUpload(headless, "rgba8888"), info, asset.Data.Length);
            if (fallback.CacheEncoding != (name == "rgba5551" ? null : "rgba8888")) throw new Exception("Wrong cache format for " + name);
            var result = TextureFixture.Prepare(fallback, payload, cache);
            var reference = TextureCompressor.Registry.TextureCoderManager.Global.GetCoder(
                WindEngine.Build.Codecs.TextureEncoders.GetFormat(encoding));
            for (int i = 0; i < result.Levels.Length; i++)
            {
                var mip = result.Levels[i];
                var src = mips[i];
                var expected = new TextureCompressor.Colors.Rgba8UNorm[mip.Width * mip.Height];
                reference.Decode(asset.Data.Span.Slice((int)src.Offset, src.Length),
                    new TextureCompressor.Bitmaps.BitmapView<TextureCompressor.Colors.Rgba8UNorm>(expected, mip.Width, mip.Height));
                if (!System.Runtime.InteropServices.MemoryMarshal.AsBytes(expected.AsSpan())
                    .SequenceEqual(result.Data.Span.Slice((int)mip.Offset, mip.Length)))
                    throw new Exception($"Different {encoding} RGBA bytes from reference at mip {i}.");
                var pixel = result.Data.Span.Slice((int)mip.Offset + mip.Length - 4, 4);
                if (Math.Abs(pixel[0]-68)>24 || Math.Abs(pixel[1]-119)>24 || Math.Abs(pixel[2]-170)>24 || pixel[3]!=255)
                    throw new Exception($"Wrong {name} {mip.Width}x{mip.Height} fallback pixel {Convert.ToHexString(pixel)}.");
            }
        }

        foreach (string encoding in new[] { "rgba5551", "etc2-rgba1", "bc2", "atc-rgba-explicit", "atc-rgba-interpolated" })
        {
            // Two uniform blocks exercise the fully transparent and opaque alpha endpoints.
            byte[] bands = new byte[8 * 4 * 4];
            for (int y = 0; y < 4; y++) for (int x = 4; x < 8; x++) bands[(y*8+x)*4+3] = 255;
            var asset = BundleImageCompiler.Encode("alpha", "images", 8, 4, bands, encoding, null);
            var mip = new AssetMip(8,4,0,asset.Data.Length,TextureLayout.Pitch(encoding,8));
            byte[] decoded = new byte[bands.Length];
            TextureDecoder.Decode(encoding, asset.Data.Span, mip, 0, decoded);
            if (decoded[3] != 0 || decoded[31] != 255) throw new Exception("Lost alpha endpoints for " + encoding);
        }

        // Each block has a different colour. A square stride on a rectangular footprint swaps edges.
        foreach (string footprint in footprints)
        {
            string encoding = "astc" + footprint;
            var format = TextureFormatInfo.Get(encoding);
            int w = format.BlockWidth*2, h = format.BlockHeight*2;
            byte[] blocks = new byte[w*h*4];
            for (int i = 0; i < w*h; i++)
            {
                blocks[i*4] = (byte)(i%w < w/2 ? 0 : 255);
                blocks[i*4+1] = (byte)(i/w < h/2 ? 0 : 255);
                blocks[i*4+3] = 255;
            }
            var asset = BundleImageCompiler.Encode("blocks","images",w,h,blocks,encoding,null);
            var mip = new AssetMip(w,h,0,64,32);
            var decoded = new byte[blocks.Length];
            TextureDecoder.Decode(encoding, asset.Data.Span, mip, 0, decoded);
            if (!blocks.AsSpan().SequenceEqual(decoded)) throw new Exception("Wrong ASTC block order for " + footprint);
        }

        byte[] blended = [63,0,0,127, 64,0,0,128];
        foreach (string encoding in new[] { "rgba5551","etc2-rgba1" })
        {
            var asset = BundleImageCompiler.Encode("cutout","images",2,1,blended,encoding,null);
            var first = asset.Image.Mips[0];
            var mip = new AssetMip(first.Width,first.Height,0,first.Length,first.RowPitch);
            var decoded = new byte[first.Width*first.Height*4];
            TextureDecoder.Decode(encoding, asset.Data.Span,mip,0,decoded);
            if (decoded[3] != 0 || decoded[7] != 255 || Math.Abs(decoded[4]-128)>20 || blended[7] != 128)
                throw new Exception("Premultiplied cutout colour or alpha threshold lost for " + encoding);
        }

        var packedInfo = new AssetTextureInfo("rgba5551", "premultiplied", "linear", [new(2,1,0,4,4)]);
        using var packed = new ResourcePayload(new byte[] { 0x83, 0x09, 0, 0 });
        foreach (string target in new[] { "argb1555", "rgba8888", "bgra8888" })
        {
            var plan = TextureUploadPlanner.PlanForDevice(new PixelUpload(headless, target), packedInfo, 4);
            var result = TextureFixture.Prepare(plan, packed, cache);
            if (plan.CacheEncoding != null || !TextureFixture.Decode(result).AsSpan().SequenceEqual(new byte[] { 8,49,8,255,0,0,0,0 }))
                throw new Exception("RGBA5551 lost channel precision for " + target);
        }
    }

    private static void VerifyHdrSources(string directory)
    {
        string hdrPath = Path.Combine(directory,"light.hdr");
        File.WriteAllBytes(hdrPath, [.. "#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 1 +X 1\n"u8, 128,64,32,131]);
        string pfmPath = Path.Combine(directory,"signed.pfm");
        using (var stream = File.Create(pfmPath))
        {
            stream.Write("PF\n1 1\n-1.0\n"u8);
            using var writer = new BinaryWriter(stream);
            writer.Write(-2f); writer.Write(4f); writer.Write(0.5f);
        }
        using var atlas = JsonDocument.Parse("""{"id":"atlas","group":"images","format":"bc6h-sfloat","images":[{"id":"a","source":"signed.pfm"}]}""");
        var atlasPage = AtlasCompiler.Compile(atlas.RootElement,directory).Single(r => r.Image != null);
        var tile = TiledImageCompiler.Compile(new("light","images",hdrPath,new Dictionary<string,string>()),"astc5x4-hdr").First();
        if (atlasPage.Image.Encoding != "bc6h-sfloat" || tile.Image.Encoding != "astc5x4-hdr")
            throw new Exception("HDR atlas or tiled image bypassed the float input path.");

        foreach (string name in new[] { "bc6h-ufloat", "bc6h-sfloat", "astc10x5-hdr" })
        {
            bool signed = name == "bc6h-sfloat";
            var asset = new BundleImageCompiler(name).Compile(new("hdr", "images", signed ? pfmPath : hdrPath, new Dictionary<string,string> { ["mipmaps"] = "true" }));
            var coder = TextureCompressor.Registry.TextureCoderManager.Global.GetCoder(WindEngine.Build.Codecs.TextureEncoders.GetFormat(name));
            foreach (var mip in asset.Image.Mips)
            {
                var pixels = new TextureCompressor.Colors.Rgba32Float[mip.Width*mip.Height];
                coder.Decode(asset.Data.Span.Slice((int)mip.Offset,mip.Length), new TextureCompressor.Bitmaps.BitmapView<TextureCompressor.Colors.Rgba32Float>(pixels,mip.Width,mip.Height));
                if (Math.Abs(pixels[0].Red - (signed ? -2 : 4)) > 0.25 || Math.Abs(pixels[0].Green - (signed ? 4 : 2)) > 0.25)
                    throw new Exception($"HDR range lost in {name} mip {mip.Width}x{mip.Height}: {pixels[0].Red}, {pixels[0].Green}");
                var fallback = new byte[mip.Width*mip.Height*4];
                TextureDecoder.Decode(name, asset.Data.Span, new(mip.Width,mip.Height,mip.Offset,mip.Length,mip.RowPitch),0,fallback);
                if (fallback[0] != (signed ? 0 : 255) || fallback[1] != 255)
                    throw new Exception("HDR software fallback did not clamp to its RGBA8888 storage range.");
            }
        }
    }

    private static void VerifyPartialMipUpload()
    {
        // The discarded tail precedes the retained levels in the blob.
        AssetMip[] mips = [new(8, 8, 48, 64, 32), new(4, 4, 32, 16, 16),
            new(2, 2, 16, 16, 16), new(1, 1, 0, 16, 16)];
        var info = new AssetTextureInfo("bc5", "opaque", "linear", mips);
        using var input = new ResourcePayload(new byte[112]);
        var driver = new PartialMipUpload(true);
        var plan = TextureUploadPlanner.PlanForDevice(driver, info, input.Bytes.Length);
        if (!plan.Native || plan.CacheEncoding != null || plan.StorageLength != 112 || plan.UploadLength != 80 ||
            plan.UploadEncoding != "bc5" || !plan.UploadLevels.SequenceEqual(mips[..2]))
            throw new Exception("Expected a compressed two-level upload without conversion.");
        var prepared = TextureFixture.Prepare(plan, input, new TextureConversionCache(null));
        using var image = TextureUploader.UploadNative(driver, prepared);
        if (!driver.Bytes.Equals(input.Bytes)) throw new Exception("Trimming mips changed the underlying buffer.");

        var fallback = TextureUploadPlanner.PlanForDevice(new PartialMipUpload(false), info, input.Bytes.Length);
        if (fallback.UploadEncoding != "rgba8888" || fallback.UploadLevels.Length != 4)
            throw new Exception("A rejected compressed prefix should preserve all levels for software decoding.");
    }

    private sealed class PartialMipUpload(bool supported) : IAssetTextureDriver, IAssetTextureMipLimit
    {
        public ReadOnlyMemory<byte> Bytes;
        public int GetMipLimit(string encoding, IReadOnlyList<AssetMip> mips) => 2;
        public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) =>
            encoding == "rgba8888" || supported && encoding == "bc5" && mips.Count == 2;
        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (encoding != "bc5" || mips.Count != 2 || mips[0].Offset + mips[0].Length > data.Length)
                throw new Exception("Driver received the wrong mip layout.");
            Bytes = data;
            return null;
        }
    }

    private static void VerifyUploadBuffers()
    {
        using var headless = new HeadlessGraphicsDriver(new TestHost());
        var bgra = new PixelUpload(headless, "bgra8888");
        var cache = new TextureConversionCache(null);
        AssetMip[] mips = [new(2, 1, 0, 8, 8), new(1, 1, 12, 4, 4)];
        var info = new AssetTextureInfo("rgba8888", "premultiplied", "linear", mips);
        byte[] original = [17, 34, 51, 68, 18, 35, 52, 69, 7, 8, 9, 10, 19, 36, 53, 70];
        byte[] expected = [51, 34, 17, 68, 52, 35, 18, 69, 7, 8, 9, 10, 53, 36, 19, 70];
        var plan = TextureUploadPlanner.PlanForDevice(bgra, info, original.Length);
        using var pool = new AssetDecodeBuffers();
        var blob = new AssetBlob(new string('1',64), 0, original.Length, original.Length, false);
        using (var owned = pool.Read(new MemoryStream(original), blob, true))
        {
            var input = owned.Bytes;
            var prepared = TextureFixture.Prepare(plan, owned, cache);
            if (!prepared.Data.Equals(input) || !prepared.Data.Span.SequenceEqual(expected) || prepared.Encoding != "bgra8888")
                throw new Exception("Owned mip data must be swizzled once in place, including alpha and gaps.");
            using var image = TextureUploader.UploadNative(bgra, prepared);
        }
        using (var reused = pool.Read(new MemoryStream(original), blob, true))
            if (!reused.Bytes.Span.SequenceEqual(original)) throw new Exception("A returned upload buffer retained BGRA pixels.");
        using var shared = new ResourcePayload(original);
        var copy = TextureFixture.Prepare(plan, shared, cache);
        if (copy.Data.Equals(shared.Bytes) || !copy.Data.Span.SequenceEqual(expected) || original[0] != 17)
            throw new Exception("Read-only source was modified during upload.");

        AssetMip[] compactLevels = [new(2, 1, 0, 4, 4), new(1, 1, 4, 2, 2)];
        byte[] compact = [0x34, 0x12, 0x78, 0x56, 0x56, 0x34];
        var compactInfo = new AssetTextureInfo("rgba4444", "premultiplied", "linear", compactLevels);
        using var packed = new ResourcePayload(compact);
        var prepared4444 = TextureFixture.Prepare(TextureUploadPlanner.PlanForDevice(bgra, compactInfo, 6), packed, cache);
        using var uploaded = TextureUploader.UploadNative(bgra, prepared4444);
        byte[] expanded = [0x33,0x22,0x11,0x44, 0x77,0x66,0x55,0x88, 0x55,0x44,0x33,0x66];
        if (!bgra.Last.Span.SequenceEqual(expanded) || !prepared4444.Data.Equals(bgra.Last) || compact[0] != 0x34 || bgra.Levels[1].Offset != 8)
            throw new Exception("16-bit upload expansion lost channels, mip layout or cache ownership.");

        var compactBlob = blob with { StoredLength = 6, Length = 6 };
        foreach (var (format, word) in new[] { ("argb4444", 0x4123), ("bgra4444", 0x3214) })
        {
            var driver = new PixelUpload(headless, format);
            using var owned = pool.Read(new MemoryStream(compact), compactBlob, true);
            var input = owned.Bytes;
            var result = TextureFixture.Prepare(TextureUploadPlanner.PlanForDevice(driver, compactInfo, 6), owned, cache);
            using var texture = TextureUploader.UploadNative(driver, result);
            if (!input.Equals(driver.Last) || BitConverter.ToUInt16(driver.Last.Span) != word)
                throw new Exception("Packed mip was not reordered in place to " + format);
        }

        var expand = TextureUploadPlanner.PlanForDevice(bgra, compactInfo, 6);
        using (var owned = pool.Read(new MemoryStream(compact), compactBlob, true, expand.Capacity))
        {
            var input = owned.Bytes;
            var result = TextureFixture.Prepare(expand, owned, cache);
            if (!result.Data[..6].Equals(input) || !result.Data.Span.SequenceEqual(expanded))
                throw new Exception("Contiguous owned mip chains must expand backward into their original allocation.");
        }
        // The small mip starts before the main image, with a gap between them.
        var scattered = compactInfo with { Mips = [new(2,1,4,4,4), new(1,1,0,2,2)] };
        byte[] sparse = [0x56,0x34,0xFF,0xFF,0x34,0x12,0x78,0x56];
        var sparsePlan = TextureUploadPlanner.PlanForDevice(bgra, scattered, sparse.Length);
        using var gaps = pool.Read(new MemoryStream(sparse), blob with { StoredLength = 8, Length = 8 }, true, sparsePlan.Capacity);
        var gapInput = gaps.Bytes;
        var pixels = TextureFixture.Prepare(sparsePlan, gaps, cache);
        if (!pixels.Data[..8].Equals(gapInput) || !pixels.Data.Slice((int)pixels.Levels[0].Offset,8).Span.SequenceEqual(expanded.AsSpan(0,8)) ||
            !pixels.Data.Slice((int)pixels.Levels[1].Offset,4).Span.SequenceEqual(expanded.AsSpan(8)))
            throw new Exception("Out-of-order mips with gaps must expand in place without overwriting later input.");
        try
        {
            TextureUploadPlanner.PlanForDevice(bgra, compactInfo with { Mips = [compactLevels[0], new(1,1,2,2,2)] }, 6);
            throw new Exception("Overlapping mip storage was accepted.");
        }
        catch (InvalidDataException) { }

        var rgb = compactInfo with { Encoding = "rgb565", Mips = [new(1,1,0,2,2)] };
        // R=3, G=37, B=27. The lower green bits distinguish this from a 4444 round trip.
        using var rgbSource = new ResourcePayload(BitConverter.GetBytes((ushort)((3 << 11) | (37 << 5) | 27)));
        foreach (string format in new[] { "rgba8888", "bgra8888", "bgr565" })
        {
            var rgbPlan = TextureUploadPlanner.PlanForDevice(new PixelUpload(headless, format), rgb, 2);
            var rgbData = TextureFixture.Prepare(rgbPlan, rgbSource, cache).Data;
            byte[] wanted = format switch
            {
                "rgba8888" => [24, 150, 222, 255], "bgra8888" => [222, 150, 24, 255],
                _ => BitConverter.GetBytes((ushort)((27 << 11) | (37 << 5) | 3))
            };
            if (rgbPlan.CacheEncoding != null || !rgbData.Span.SequenceEqual(wanted))
                throw new Exception("RGB565 did not keep its original precision for " + format);
        }
    }

    private static void VerifyCacheReads(string directory)
    {
        const int width = 32;
        byte[] pixels = new byte[width * width * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 17; pixels[i+1] = 34; pixels[i+2] = 51; pixels[i+3] = 68;
        }
        using var doc = JsonDocument.Parse("""{"package":"cache"}""");
        using var builder = new AssetBundleBuilder(doc.RootElement);
        builder.Add(BundleImageCompiler.Encode("Page", "page", width, width, pixels, "bc3", null));
        builder.Write(Path.Combine(directory, "cache.catalog"));
        var catalogBytes = File.ReadAllBytes(Path.Combine(directory, "cache.catalog"));
        var metadata = AssetMetadata.ReadCatalog(new MemoryStream(catalogBytes));
        var bundleBytes = File.ReadAllBytes(Path.Combine(directory, metadata.Bundles.Single().Hash + ".bundle"));
        var blob = AssetBundle.ReadIndex(new MemoryStream(bundleBytes)).Values.Single();
        if (!blob.Zstd) throw new Exception("The I/O fixture needs an outer Zstd layer.");

        long readBytes = 0;
        int opens = 0;
        var storage = new LooseAssetStorage(name =>
        {
            if (name.EndsWith(".catalog")) return new MemoryStream(catalogBytes);
            Interlocked.Increment(ref opens);
            return new CountBlobReads(bundleBytes, blob.Offset, count => Interlocked.Add(ref readBytes, count));
        }) { WorkerSafe = true };
        string cachePath = Path.Combine(directory, "io-cache");
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var manager = new ResourceManager();
        manager.Register(new ImageResourceLoader(render, cachePath));
        manager.MountAssetCatalog("cache", "cache.catalog", storage);
        var page = manager.Get<Image>(new("cache", "Page"));
        int[] first = new int[width * width], later = new int[first.Length];
        using (var lease = page.Load()) render.GraphicsDriver.GetImageData(lease.Value, first);
        if (readBytes != blob.StoredLength) throw new Exception("A cold load must read exactly one Zstd payload.");
        string file = Directory.GetFiles(Path.Combine(cachePath, "textures", "v1"), "*.tex").Single();
        var cached = File.ReadAllBytes(file);
        int expected = cached[0] | (cached[1] << 8) | (cached[2] << 16) | (cached[3] << 24);
        if (cached.Length != pixels.Length + 32 || first[0] != expected)
            throw new Exception("BC3 fallback must persist RGBA8888 and present the exact cached pixel.");

        readBytes = 0; opens = 0;
        using (var lease = page.Load()) render.GraphicsDriver.GetImageData(lease.Value, later);
        using (var preload = page.BeginGroupPreload())
        {
            if (!preload.Advance(TimeSpan.FromSeconds(10))) throw new Exception("Cache preload timed out.");
            using var lease = page.Load();
            render.GraphicsDriver.GetImageData(lease.Value, later);
        }
        if (readBytes != 0 || opens != 0 || !first.AsSpan().SequenceEqual(later))
            throw new Exception("Warm sync/worker loads must bypass bundle pixels and preserve the upload layout.");

        cached[0] ^= 0xFF;
        File.WriteAllBytes(file, cached);
        using (var lease = page.Load()) render.GraphicsDriver.GetImageData(lease.Value, later);
        if (readBytes != blob.StoredLength || !first.AsSpan().SequenceEqual(later) || File.ReadAllBytes(file)[0] == cached[0])
            throw new Exception("Invalid .tex entries must be regenerated from the bundle.");
    }

    private sealed class CountBlobReads(byte[] bytes, long start, Action<int> count) : MemoryStream(bytes, writable: false)
    {
        public override int Read(byte[] buffer, int offset, int length)
        {
            int read = base.Read(buffer, offset, length);
            count((int)Math.Clamp(Position - start, 0, read));
            return read;
        }
    }

    private sealed class PixelUpload(HeadlessGraphicsDriver graphics, string format, int maxSize = 4096) : IAssetTextureDriver
    {
        public int MaxAssetTextureWidth => maxSize;
        public int MaxAssetTextureHeight => maxSize;
        public ReadOnlyMemory<byte> Last;
        public IReadOnlyList<AssetMip> Levels;
        public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) => encoding == format;
        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> bytes)
        {
            if (encoding != format) throw new Exception("Incorrect upload encoding.");
            Last = bytes; Levels = mips;
            return graphics.CreateImage(1, 1);
        }
    }

    private static void VerifyBasisMipChains()
    {
        const int width = 19, height = 13;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int offset = (y * width + x) * 4;
            pixels[offset] = (byte)(40 + x * 4);
            pixels[offset + 1] = (byte)(50 + y * 4);
            pixels[offset + 2] = (byte)(30 + x + y);
            pixels[offset + 3] = (byte)(140 + x + y);
        }
        foreach (var (format, zstd, opaque) in new[] { (BasisUniversal.BasisTextureFormat.Etc1S, false, false),
            (BasisUniversal.BasisTextureFormat.UastcLdr4x4, false, false), (BasisUniversal.BasisTextureFormat.UastcLdr4x4, true, false),
            (BasisUniversal.BasisTextureFormat.Etc1S, false, true),
            (BasisUniversal.BasisTextureFormat.UastcLdr4x4, false, true), (BasisUniversal.BasisTextureFormat.UastcLdr4x4, true, true) })
        {
            var options = new BasisUniversal.BasisEncoderOptions
            {
                Format = format, QualityLevel = 75, EffortLevel = 2,
                Flags = BasisUniversal.BasisCompressionFlags.Ktx2Output | BasisUniversal.BasisCompressionFlags.GenerateMipsClamp
                    | (zstd ? BasisUniversal.BasisCompressionFlags.Ktx2UastcZstd : 0)
            };
            if (opaque) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            var ktx = BasisUniversal.BasisUniversalCodec.EncodeKtx2(pixels, width, height, options);
            using var reference = BasisUniversal.BasisKtx2Texture.Open(ktx);
            var layout = BasisContainer.Describe(ktx);
            if (layout.Mips.Length < 2 || (BasisContainer.Supercompression(ktx) == 2) != zstd)
                throw new Exception("Basis fixture has an unexpected mip chain or supercompression.");
            using var payload = new ResourcePayload(ktx);
            var info = new AssetTextureInfo(layout.Encoding, opaque ? "opaque" : "premultiplied", "linear", layout.Mips);
            var cache = new TextureConversionCache(null);
            using var graphics = new HeadlessGraphicsDriver(new TestHost());
            foreach (string upload in new[] { "rgba4444", "rgba8888", "bgra8888", "astc6x6", "pvrtc1-4", "bc2" })
            {
                var backend = new PixelUpload(graphics, upload);
                var plan = TextureUploadPlanner.PlanForDevice(backend, info, ktx.Length);
                var prepared = TextureFixture.Prepare(plan, payload, cache);
                bool nativeRgba = upload is "rgba8888" or "bgra8888";
                if (prepared.Encoding != (nativeRgba ? upload : "rgba8888") ||
                    prepared.Native != nativeRgba || plan.CacheEncoding != "rgba8888")
                    throw new Exception("Wrong Basis pixel fallback for " + upload);
                if (!nativeRgba)
                {
                    if (prepared.Levels.Length != 1) throw new Exception("Generic graphics API only accepts mip zero.");
                    continue;
                }
                using var image = TextureUploader.UploadNative(backend, prepared);
                if (backend.Levels.Count != layout.Mips.Length) throw new Exception("Lost Basis mip levels.");
                for (int i = 0; i < prepared.Levels.Length; i++)
                {
                    var mip = prepared.Levels[i];
                    var referencePixels = reference.TranscodeImageLevel(BasisUniversal.TranscoderTextureFormat.Rgba32, i).Span;
                    var rgba = prepared.Data.Span.Slice((int)mip.Offset, mip.Length).ToArray();
                    if (upload == "bgra8888") PixelConverter.SwapRedBlue(rgba);
                    if (!rgba.AsSpan().SequenceEqual(referencePixels))
                        throw new Exception($"Incorrect {layout.Encoding} to RGBA8888 at mip {i}.");
                }
            }
            if (!opaque)
            {
                var etcOnly = TextureUploadPlanner.PlanForDevice(new PixelUpload(graphics, "etc1"), info, ktx.Length);
                if (etcOnly.CacheEncoding != "rgba8888") throw new Exception("ETC1 output would discard Basis alpha.");
            }
            foreach (var target in new[] { BasisTarget.Astc, BasisTarget.Bc7, BasisTarget.Bc3, BasisTarget.Etc1, BasisTarget.Etc2 })
            {
                if (layout.Encoding == "etc1s" && target is not (BasisTarget.Etc2 or BasisTarget.Bc3)) continue;
                if (target == BasisTarget.Etc1 && !opaque) continue;
                var encoding = target switch { BasisTarget.Astc => "astc4x4", BasisTarget.Bc7 => "bc7", BasisTarget.Bc3 => "bc3", BasisTarget.Etc1 => "etc1", _ => "etc2-rgba" };
                var plan = TextureUploadPlanner.PlanForDevice(new PixelUpload(graphics, encoding), info, ktx.Length);
                var result = TextureFixture.Prepare(plan, payload, cache);
                for (int i = 0; i < layout.Mips.Length; i++)
                {
                    var source = layout.Mips[i];
                    var level = result.Levels[i];
                    if (level.Width != source.Width || level.Height != source.Height ||
                        result.Encoding != encoding || level.RowPitch != (encoding == "etc1" ? 8 : 16) * ((source.Width + 3) / 4) ||
                        level.Length != level.RowPitch * ((source.Height + 3) / 4))
                        throw new Exception("Invalid transcoded mip layout.");
                    if (layout.Encoding == "uastc")
                    {
                        var nativeFormat = target switch
                        {
                            BasisTarget.Astc => BasisUniversal.TranscoderTextureFormat.AstcLdr4x4Rgba,
                            BasisTarget.Bc7 => BasisUniversal.TranscoderTextureFormat.Bc7Rgba,
                            BasisTarget.Etc2 => BasisUniversal.TranscoderTextureFormat.Etc2Rgba,
                            BasisTarget.Etc1 => BasisUniversal.TranscoderTextureFormat.Etc1Rgb,
                            BasisTarget.Bc3 => BasisUniversal.TranscoderTextureFormat.Bc3Rgba,
                            _ => throw new ArgumentOutOfRangeException()
                        };
                        var referenceBlocks = reference.TranscodeImageLevel(nativeFormat, i);
                        if (!referenceBlocks.Span.SequenceEqual(result.Data.Span.Slice((int)level.Offset, level.Length)))
                            throw new Exception($"Different {result.Encoding} block bytes from basisu at mip {i}.");
                        continue;
                    }
                    var expected = reference.TranscodeImageLevel(BasisUniversal.TranscoderTextureFormat.Rgba32, i).Span;
                    var actual = new byte[expected.Length];
                    TextureDecoder.Decode(result.Encoding, result.Data.Span, level, i, actual);
                    for (int c = 0; c < 4; c++)
                    {
                        int error = 0;
                        if (opaque && c == 3 && actual.Where((_, index) => index % 4 == 3).Any(a => a != 255))
                            throw new Exception("Opaque ETC1S lost alpha in " + encoding);
                        for (int p = c; p < actual.Length; p += 4) error += Math.Abs(expected[p] - actual[p]);
                        if (error > source.Width * source.Height * 12)
                            throw new Exception($"Incorrect {layout.Encoding} to {result.Encoding} mip {i}, channel {c}, mean error {(double)error / (source.Width * source.Height):F1}.");
                    }
                }
            }
        }
    }

    private static void VerifySharedPreparation(string directory)
    {
        int opens = 0, owner = Environment.CurrentManagedThreadId;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var storage = new LooseAssetStorage(name =>
        {
            if (name.EndsWith(".bundle", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref opens);
                if (Environment.CurrentManagedThreadId == owner) throw new Exception("Duplicate synchronous read.");
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            }
            return File.OpenRead(Path.Combine(directory, name));
        }) { WorkerSafe = true };
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var manager = new ResourceManager();
        manager.Register(new ImageResourceLoader(render));
        manager.MountAssetCatalog("demo", "demo.catalog", storage);
        var page = manager.Get<Image>(new("demo", "Page0"));
        var initial = manager.CaptureResidency("demo").Single(x => x.Id == page.Id);
        if (initial.IsLoaded || initial.LastLoadOrder != 0 || opens != 0) throw new Exception("Inventory read bundle data.");
        using var first = page.BeginPreload();
        using var second = page.BeginPreload();
        using var third = page.BeginPreload();
        using var delayed = page.BeginPreload();
        try
        {
            if (first.Advance(TimeSpan.Zero) || !entered.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            if (second.Advance(TimeSpan.Zero) || third.Advance(TimeSpan.Zero) || delayed.Advance(TimeSpan.Zero))
                throw new Exception("Shared preparation completed before its read.");
            first.Dispose();
        }
        finally { release.Set(); }
        if (!second.Advance(TimeSpan.FromSeconds(5)) || !third.Advance(TimeSpan.FromSeconds(5)) || opens != 1)
            throw new Exception($"Expected one read for three subscribers including cancellation, got {opens}.");
        using var lease = page.Load();
        if (opens != 1 || lease.Value.Width != 256) throw new Exception("Prepared image was not reused.");
        var live = manager.CaptureResidency("demo").Single(x => x.Id == page.Id);
        if (!live.IsLoaded || live.LeaseCount != 4 || live.TextureWidth != 256 || live.LastLoadOrder == 0)
            throw new Exception("Incorrect residency snapshot.");
        lease.Dispose();
        second.Dispose();
        third.Dispose();
        if (!delayed.Advance(TimeSpan.Zero) || opens != 1 || page.Value.Width != 256)
            throw new Exception("A slower subscriber lost its shared image when the others released.");
        delayed.Dispose();
        var released = manager.CaptureResidency("demo").Single(x => x.Id == page.Id);
        if (released.IsLoaded || released.LeaseCount != 0 || released.LastLoadOrder != live.LastLoadOrder)
            throw new Exception("Residency lost load history.");
    }

    private static void VerifyCancelledWorkerUnmount(string directory)
    {
        int owner = Environment.CurrentManagedThreadId;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var finishedOpen = new ManualResetEventSlim();
        var storage = new LooseAssetStorage(name =>
        {
            if (Environment.CurrentManagedThreadId != owner)
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                finishedOpen.Set();
            }
            return File.OpenRead(Path.Combine(directory, name));
        }) { WorkerSafe = true };
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var manager = new ResourceManager();
        manager.Register(new ImageResourceLoader(render));
        manager.MountAssetCatalog("demo", "demo.catalog", storage);
        using (var preload = manager.Get<Image>(new("demo", "Page0")).BeginPreload())
        {
            preload.Advance(TimeSpan.Zero);
            if (!entered.Wait(TimeSpan.FromSeconds(5))) throw new Exception("Texture worker did not read the source.");
        }
        var unblock = Task.Run(() => { Thread.Sleep(50); release.Set(); });
        bool finishedAtUnmount;
        try
        {
            manager.Unmount("demo");
            finishedAtUnmount = finishedOpen.IsSet;
        }
        finally { release.Set(); unblock.GetAwaiter().GetResult(); }
        if (!finishedAtUnmount) throw new Exception("Unmount returned while a canceled worker still accessed the host.");
    }

    private static void VerifyPaddedImage(string directory)
    {
        const int width = 19, height = 13;
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 238; pixels[i+3] = 255; }
        var authorPage = BundleImageCompiler.EncodePixels("page","g",width,height,pixels,"astc6x6",null,atlasPage:true);
        if (authorPage.Image.Mips[0] is not { Width:32, Height:16 } || authorPage.Properties["contentWidth"] != "19")
            throw new Exception("Pre-authored ASTC atlas lost its logical or power-of-two extent.");
        var astc = BundleImageCompiler.Encode("odd-astc", "g", width, height, pixels, "astc6x6", null);
        if (astc.Image.Mips[0] is not { Width:24, Height:18, Length:192 } || astc.Properties["contentHeight"] != "13")
            throw new Exception("ASTC 6x6 should occupy four by three blocks.");
        var tiny = BundleImageCompiler.Encode("small", "g", 3, 2, new byte[24], "pvrtc1-4", null);
        if (tiny.Image.Mips[0] is not { Width:4, Height:2, Length:32 })
            throw new Exception("PVRTC1 mip dimensions and minimum encoded byte footprint differ.");
        var asset = BundleImageCompiler.Encode("odd", "g", width, height, pixels, "bc3", null);
        if (asset.Image.Mips[0] is not { Width:20, Height:16 }) throw new Exception("BC3 physical size");
        using var json = JsonDocument.Parse("""{"package":"odd"}""");
        using var builder = new AssetBundleBuilder(json.RootElement);
        builder.Add(asset);
        builder.Add(BundleImageCompiler.Encode("sheet", "g", 2, 1, [255,0,0,255, 0,0,255,255], "rgba8888", null));
        builder.Write(Path.Combine(directory,"odd.catalog"));
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var manager = new ResourceManager();
        manager.Register(new ImageResourceLoader(render));
        manager.MountAssetCatalog("odd","odd.catalog",new LooseAssetStorage(directory));
        using var sheet = manager.Get<Image>(new("odd","sheet")).Load();
        var child = render.GraphicsDriver.CreateImage(sheet.Value, 1, 0, 1, 1);
        int[] region = new int[1];
        render.GraphicsDriver.GetImageData(child, region);
        if ((uint)region[0] != 0xffff0000) throw new Exception("Atlas child read its neighbour.");
        using var childCopy = render.GraphicsDriver.CreateImageCopy(child);
        if (childCopy.Width != 1) throw new Exception("Copy included neighbouring sprites.");
        render.GraphicsDriver.SetImageData(child, [unchecked((int)0xff00ff00)]);
        int[] both = new int[2];
        render.GraphicsDriver.GetImageData(sheet.Value, both);
        if ((uint)both[0] != 0xff0000ff || (uint)both[1] != 0xff00ff00)
            throw new Exception("Atlas child write touched another pixel.");
        using var loaded = manager.Get<Image>(new("odd","odd")).Load();
        var image = loaded.Value;
        if (image.Width != width || image.Height != height || image.TextureWidth != 20 || image.TextureHeight != 16)
            throw new Exception("Logical and physical BC3 extents were conflated.");
        int[] before = new int[width*height], after = new int[width*height];
        render.GraphicsDriver.GetImageData(image,before);
        render.GraphicsDriver.SetImageData(image,new Rect(width-1,height-1,1,1),new byte[]{0,255,0,255});
        render.GraphicsDriver.GetImageData(image,after);
        if (after[^1] != unchecked((int)0xff00ff00) || !before.AsSpan(0,before.Length-1).SequenceEqual(after.AsSpan(0,after.Length-1)))
            throw new Exception("Editing a padded asset changed another logical pixel.");
        using var copy = render.GraphicsDriver.CreateImageCopy(image);
        if (copy.Width != width || copy.Height != height) throw new Exception("Physical padding leaked into the copied image.");
        int[] copied = new int[after.Length];
        render.GraphicsDriver.GetImageData(copy, copied);
        if (!copied.AsSpan().SequenceEqual(after)) throw new Exception("Copied logical rows have incorrect pitch.");
    }

    private static void VerifyTransparency()
    {
        const int width = 16;
        byte[] color = [34, 68, 102, 136];
        var source = new byte[width * width * 4];
        for (int offset = 0; offset < source.Length; offset += 4) color.CopyTo(source, offset);
        foreach (string encoding in new[] { "rgba8888", "rgba4444", "bc3", "bc7", "etc2-rgba", "astc4x4", "astc6x6", "pvrtc1-4", "uastc", "etc1s" })
        {
            var asset = BundleImageCompiler.Encode("Alpha", "images", width, width, source, encoding, null);
            var level = asset.Image.Mips[0];
            var mip = new AssetMip(level.Width, level.Height, level.Offset, level.Length, level.RowPitch);
            int pixelCount = level.Width * level.Height;
            var pixels = new byte[pixelCount * 4];
            TextureDecoder.Decode(encoding, asset.Data.Span, mip, 0, pixels);
            for (int i = 0; i < pixelCount; i++)
            {
                var pixel = pixels.AsSpan(i * 4, 4);
                for (int c = 0; c < 4; c++)
                    if (Math.Abs(pixel[c] - color[c]) > 17)
                        throw new Exception($"Transparent {encoding} pixel {i}: {Convert.ToHexString(pixel)}.");
            }
        }
        foreach (string opaque in new[] { "etc1", "rgb565" })
        {
            try { BundleImageCompiler.Encode("Alpha", "images", width, width, source, opaque, null); }
            catch (InvalidDataException) { continue; }
            throw new Exception($"Accepted transparency in {opaque}.");
        }
    }

    private sealed class BlockUpload(HeadlessGraphicsDriver driver) : IAssetTextureDriver
    {
        internal string Encoding;
        internal byte Red;
        internal string Expected = "bc3";
        public bool SupportsAssetTexture(string encoding,IReadOnlyList<AssetMip> mips) => encoding == Expected;
        public DeviceImage CreateAssetTexture(string encoding,IReadOnlyList<AssetMip> mips,ReadOnlyMemory<byte> bytes)
        {
            var mip = mips[0];
            byte[] pixels = new byte[mip.Width*mip.Height*4];
            TextureDecoder.Decode(encoding, bytes.Span,mip,0,pixels);
            Red = pixels[0];
            Encoding = encoding;
            return driver.CreateImage(1,1);
        }
    }
}
