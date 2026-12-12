using BasisUniversal;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Textures;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Conversion;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Upload;
using WindEngine.Textures.Basis;

internal static class AssetBasisMatrixTests
{
    private static readonly (string Name, TranscoderTextureFormat Native)[] Common =
    [
        ("etc1", TranscoderTextureFormat.Etc1Rgb), ("etc2-rgba", TranscoderTextureFormat.Etc2Rgba),
        ("bc1", TranscoderTextureFormat.Bc1Rgb), ("bc3", TranscoderTextureFormat.Bc3Rgba),
        ("bc4", TranscoderTextureFormat.Bc4R), ("bc5", TranscoderTextureFormat.Bc5Rg),
        ("bc7", TranscoderTextureFormat.Bc7Rgba), ("eac-r11", TranscoderTextureFormat.Etc2EacR11),
        ("eac-rg11", TranscoderTextureFormat.Etc2EacRg11), ("astc4x4", TranscoderTextureFormat.AstcLdr4x4Rgba),
        ("pvrtc1-4-rgb", TranscoderTextureFormat.Pvrtc1_4Rgb), ("pvrtc1-4", TranscoderTextureFormat.Pvrtc1_4Rgba)
    ];
    private static readonly (string Name, TranscoderTextureFormat Native)[] Etc1sOnly =
    [
        ("pvrtc2-4", TranscoderTextureFormat.Pvrtc2_4Rgba),
        ("atc-rgb", TranscoderTextureFormat.AtcRgb), ("atc-rgba-interpolated", TranscoderTextureFormat.AtcRgba),
        ("fxt1-rgb", TranscoderTextureFormat.Fxt1Rgb)
    ];

    internal static void Run()
    {
        VerifySelection();
        // POT/NPOT, rectangular Morton order, clipped blocks and mips below 8x8.
        foreach (var (width, height) in new[] { (32, 16), (19, 13) })
        foreach (bool opaque in new[] { false, true })
        foreach (var (format, zstd) in new[] { (BasisTextureFormat.Etc1S, false),
            (BasisTextureFormat.UastcLdr4x4, false), (BasisTextureFormat.UastcLdr4x4, true) })
        {
            bool etc1s = format == BasisTextureFormat.Etc1S;
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int at = (y * width + x) * 4;
                pixels[at] = (byte)(30 + 160 * x / width);
                pixels[at + 1] = (byte)(55 + 140 * y / height);
                pixels[at + 2] = (byte)(80 + 100 * (x + y) / (width + height));
                pixels[at + 3] = opaque ? (byte)255 : (byte)(80 + 150 * (width - x + y) / (width + height));
            }
            var ktx = BasisUniversalCodec.EncodeKtx2(pixels, width, height, new BasisEncoderOptions
            {
                Format = format, QualityLevel = 75, EffortLevel = 2,
                Flags = BasisCompressionFlags.Ktx2Output | BasisCompressionFlags.GenerateMipsClamp |
                    (zstd ? BasisCompressionFlags.Ktx2UastcZstd : 0)
            });
            using var reference = BasisKtx2Texture.Open(ktx);
            var input = BasisContainer.Describe(ktx);
            var info = new AssetTextureInfo(input.Encoding, opaque ? "opaque" : "premultiplied", "linear", input.Mips);
            for (int i = 0; i < input.Mips.Length; i++)
            {
                var mip = input.Mips[i];
                var rgba = new byte[mip.Width * mip.Height * 4];
                TextureDecoder.Decode(input.Encoding, ktx, mip, i, rgba);
                if (!reference.TranscodeImageLevel(TranscoderTextureFormat.Rgba32, i).Span.SequenceEqual(rgba))
                    throw new Exception($"Different single-level {input.Encoding} pixels at {i}, Zstd={zstd}, opaque={opaque}.");
            }
            CheckTruncation(ktx, input.Encoding, input.Mips[0]);
            using var payload = new ResourcePayload(ktx) { Texture = info };
            var both = Common.Concat(Etc1sOnly);
            foreach (var (name, native) in both)
            {
                bool data = name is "bc4" or "bc5" or "eac-r11" or "eac-rg11";
                bool rgb = name is "etc1" or "bc1" or "pvrtc1-4-rgb" or "atc-rgb" or "fxt1-rgb";
                bool pv1 = TextureFormatInfo.IsPvrtc1(name);
                bool supported = (etc1s || !Etc1sOnly.Any(x => x.Name == name)) && (!rgb || opaque) &&
                    (!pv1 || (width & (width - 1)) == 0 && (height & (height - 1)) == 0);
                var backend = new OnlyFormat(name);
                var plan = TextureUploadPlanner.PlanForDevice(backend, info, ktx.Length);
                if (plan.CacheEncoding != (supported && !data ? name : "rgba8888"))
                    throw new Exception($"Unexpected automatic transcode {input.Encoding} → {name}.");
                if (!supported)
                {
                    try { AssetBasisTexture.Transcode(ktx, name, opaque); }
                    catch (NotSupportedException) { continue; }
                    throw new Exception($"Explicit operation accepted unsupported {input.Encoding} → {name}.");
                }

                var (bytes, levels) = AssetBasisTexture.Transcode(ktx, name, opaque);
                if (!data)
                {
                    var prepared = TextureConverter.Prepare(plan, payload, new TextureConversionCache(null));
                    if (!prepared.Native || !prepared.Data.Span.SequenceEqual(bytes))
                        throw new Exception($"GPU preparation differs from explicit transcode to {name}.");
                }

                int offset = 0;
                for (int i = 0; i < levels.Length; i++)
                {
                    var mip = levels[i];
                    int columns = (mip.Width + 3) / 4, rows = (mip.Height + 3) / 4;
                    int size = name switch
                    {
                        "pvrtc1-4" or "pvrtc1-4-rgb" => Math.Max(2, columns) * Math.Max(2, rows) * 8,
                        "fxt1-rgb" => ((mip.Width + 7) / 8) * rows * 16,
                        "etc1" or "bc1" or "bc4" or "eac-r11" or "atc-rgb" or "pvrtc2-4"
                            => columns * rows * 8,
                        _ => columns * rows * 16
                    };
                    if (mip.Offset != offset || mip.Length != size || mip.Width != input.Mips[i].Width ||
                        mip.Height != input.Mips[i].Height)
                        throw new Exception($"Wrong {name} mip {i} layout.");
                    offset += size;

                    if (!etc1s || pv1)
                    {
                        var expectedBlocks = reference.TranscodeImageLevel(native, i).Span;
                        var actualBlocks = bytes.AsSpan((int)mip.Offset, size);
                        bool same = pv1 ? MatchesPvrtc(expectedBlocks, actualBlocks, columns, rows) :
                            expectedBlocks.SequenceEqual(actualBlocks);
                        if (!same) throw new Exception($"Different {name} blocks from official {input.Encoding} at mip {i} ({width}x{height}, Zstd={zstd}).");
                    }
                    var expected = reference.TranscodeImageLevel(TranscoderTextureFormat.Rgba32, i).Span;
                    var actual = new byte[expected.Length];
                    TextureDecoder.Decode(name, bytes, mip, i, actual);
                    int channels = name is "bc4" or "eac-r11" ? 1 : data ? 2 : 4;
                    for (int c = 0; c < channels; c++)
                    {
                        double error = 0;
                        for (int at = 0; at < actual.Length; at += 4)
                        {
                            int expectedChannel = data && c == 1 ? 3 : c;
                            if (c == 3 && (opaque || rgb) && actual[at + c] < (!etc1s && name == "bc7" ? 254 : 255))
                                throw new Exception($"{input.Encoding} to {name} produced alpha {actual[at + c]} at {mip.Width}x{mip.Height}, Zstd={zstd}.");
                            error += Math.Abs(actual[at + c] - expected[at + expectedChannel]);
                        }
                        double mean = error / (actual.Length / 4);
                        // UASTC and PVRTC1 are held to exact official block parity above.
                        if (etc1s && !pv1 && mean > 22)
                            throw new Exception($"{input.Encoding} to {name} at {mip.Width}x{mip.Height}, channel {c}: mean error {mean:F1}");
                    }
                    if (data)
                        for (int at = 0; at < actual.Length; at += 4)
                            if ((channels == 1 && actual[at + 1] != 0) || actual[at + 2] != 0 || actual[at + 3] != 255)
                                throw new Exception($"{name} has wrong default channel values.");
                }
                if (levels.Length != input.Mips.Length || offset != bytes.Length)
                    throw new Exception($"Wrong end of {name} mip chain.");
            }
        }
    }

    private static void CheckTruncation(byte[] ktx, string encoding, AssetMip mip)
    {
        var rgba = new byte[mip.Width * mip.Height * 4];
        var truncated = ktx.AsMemory(0, (int)mip.Offset + mip.Length - 1);
        Reject(() => AssetBasisTexture.Transcode(truncated, "bc3"));
        Reject(() => TextureDecoder.Decode(encoding, truncated.Span, mip, 0, rgba));
        Reject(() => TextureDecoder.Decode(encoding, ktx, mip with { RowPitch = 1 }, 0, rgba));
        if (encoding == "etc1s")
        {
            // Keep the KTX2 ranges valid but shorten the declared RGB slice within BasisLZ.
            byte[] damaged = (byte[])ktx.Clone();
            int global = checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(damaged.AsSpan(64)));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(damaged.AsSpan(global + 28), 1);
            Reject(() => AssetBasisTexture.Transcode(damaged, "bc3"));
        }

        static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid Basis data was accepted.");
        }
    }

    private static bool MatchesPvrtc(ReadOnlySpan<byte> reference, ReadOnlySpan<byte> actual, int columns, int rows)
    {
        if (columns >= 2 && rows >= 2) return reference.SequenceEqual(actual);
        int width = Math.Max(columns, 2), height = Math.Max(rows, 2);
        int bits = System.Numerics.BitOperations.TrailingZeroCount((uint)Math.Min(width, height));
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int index = ((width > height ? x : y) >> bits) << (2 * bits);
            for (int bit = 0; bit < bits; bit++)
                index |= ((y >> bit) & 1) << (2 * bit) | ((x >> bit) & 1) << (2 * bit + 1);
            int unpadded = (y % rows) * columns + x % columns;
            if (!reference.Slice(unpadded * 8, 8).SequenceEqual(actual.Slice(index * 8, 8))) return false;
        }
        return true;
    }

    private static void VerifySelection()
    {
        // The browser must predict the same cache target and byte count before opening a bundle.
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "basis-selection.json");
        using var cases = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var item in cases.RootElement.EnumerateArray())
        {
            var info = new AssetTextureInfo(item[0].GetString(), item[1].GetString(), "linear", [new(5, 7, 0, 17, 0)]);
            var device = new OnlyFormat(item[2].GetString().Split(' '));
            var plan = TextureUploadPlanner.PlanForDevice(device, info, 17);
            if (plan.CacheEncoding != item[3].GetString() || plan.StorageLength != item[4].GetInt32())
                throw new Exception($"Incorrect Basis selection for {item}: {plan.CacheEncoding} / {plan.StorageLength}.");
        }

        if (RawTextureFormats.GetDataSize(32, 16, 0, (uint)RawTextureFormat.RgbaPvrtcI4bpp) != 512 ||
            TextureLayout.ByteCount("pvrtc1-4", 32, 16) != 256)
            throw new Exception("Raw and catalog PVRTC1 padding policies changed.");
        foreach (var value in Enum.GetValues<RawTextureFormat>())
            if (!RawTextureFormats.TryGetInfo((uint)value, out _))
                throw new Exception($"Missing raw format {value}.");
    }

    private sealed class OnlyFormat(params string[] formats) : IAssetTextureDriver
    {
        public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) => formats.Contains(encoding);
        public WindEngine.Graphics.Imaging.DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
            => throw new NotSupportedException();
    }
}
