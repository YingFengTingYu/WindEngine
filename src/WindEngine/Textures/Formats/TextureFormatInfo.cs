namespace WindEngine.Textures.Formats;

// Layouts are for a single 2D mip. BasisLZ and Zstd sizes come from their KTX2 container.
internal readonly record struct TextureFormatInfo(int BlockWidth, int BlockHeight, int BytesPerBlock,
    BlockEncoding Encoding = BlockEncoding.Pixels)
{
    // Footprint indices follow the Khronos ASTC 2D format order used by graphics drivers.
    private static readonly (string Name, int Width, int Height)[] Astc =
    [
        ("astc4x4", 4, 4), ("astc5x4", 5, 4), ("astc5x5", 5, 5), ("astc6x5", 6, 5),
        ("astc6x6", 6, 6), ("astc8x5", 8, 5), ("astc8x6", 8, 6), ("astc8x8", 8, 8),
        ("astc10x5", 10, 5), ("astc10x6", 10, 6), ("astc10x8", 10, 8), ("astc10x10", 10, 10),
        ("astc12x10", 12, 10), ("astc12x12", 12, 12)
    ];

    private static readonly string[] FixedEncodings =
    [
        "rgba8888", "rgb565", "rgba4444", "rgba5551", "bgra8888", "argb1555", "argb4444", "bgra4444", "bgr565",
        "bc1", "bc2", "bc3", "bc4", "bc5", "bc6h-ufloat", "bc6h-sfloat", "bc7",
        "etc1", "etc2-rgb", "etc2-rgba1", "etc2-rgba", "eac-r11", "eac-rg11",
        "atc-rgb", "atc-rgba-explicit", "atc-rgba-interpolated", "fxt1-rgb",
        "pvrtc1-2-rgb", "pvrtc1-2-rgba", "pvrtc1-4-rgb", "pvrtc1-4", "pvrtc2-2", "pvrtc2-4"
    ];

    internal static IEnumerable<string> AssetEncodings()
    {
        foreach (var name in FixedEncodings) yield return name;
        foreach (var block in Astc)
        {
            yield return block.Name;
            yield return block.Name + "-hdr";
        }
    }

    internal static bool TryAstc(string encoding, out int index, out bool hdr)
    {
        hdr = false;
        if (encoding.StartsWith("astc", StringComparison.Ordinal))
        {
            bool suffix = encoding.EndsWith("-hdr", StringComparison.Ordinal);
            var name = suffix ? encoding.AsSpan(0, encoding.Length - 4) : encoding.AsSpan();
            for (int i = 0; i < Astc.Length; i++)
            {
                if (!name.SequenceEqual(Astc[i].Name)) continue;
                hdr = suffix;
                index = i;
                return true;
            }
        }
        index = -1;
        return false;
    }

    internal bool Twiddled => Encoding is BlockEncoding.Pvrtc1Rgb or BlockEncoding.Pvrtc1Rgba;
    internal int MinimumBlocks => Twiddled ? 2 : Encoding == BlockEncoding.Pvrtc2 ? 1 : 0;
    internal int Columns(int width) => Math.Max(MinimumBlocks, 1 + (width - 1) / BlockWidth);
    internal int Rows(int height) => Math.Max(MinimumBlocks, 1 + (height - 1) / BlockHeight);

    internal (int Pitch, int Length) Measure(int width, int height)
    {
        BclCompat.ThrowIfNegativeOrZero(width);
        BclCompat.ThrowIfNegativeOrZero(height);
        if (Twiddled && (!BclCompat.IsPow2(width) || !BclCompat.IsPow2(height)))
            throw new ArgumentException("PVRTC1 textures require power-of-two dimensions.");
        int row = checked(Columns(width) * BytesPerBlock);
        return (Twiddled ? 0 : row, checked(row * Rows(height)));
    }

    internal static bool IsPvrtc1(string encoding) => encoding is "pvrtc1-2-rgb" or "pvrtc1-2-rgba" or "pvrtc1-4-rgb" or "pvrtc1-4";
    internal static string CanonicalName(string encoding) => encoding switch
    {
        "pvrtc1-4-rgba" => "pvrtc1-4",
        "bc6h" => "bc6h-ufloat",
        _ => encoding
    };

    internal static TextureFormatInfo Get(string encoding) => encoding switch
    {
        "rgba8888" or "bgra8888" => new(1, 1, 4),
        "rgba4444" or "rgba5551" or "rgb565" or "argb1555" or "argb4444" or "bgra4444" or "bgr565" => new(1, 1, 2),
        "bc1" => new(4, 4, 8, BlockEncoding.Bc1),
        "bc2" => new(4, 4, 16, BlockEncoding.Bc2),
        "bc3" => new(4, 4, 16, BlockEncoding.Bc3),
        "bc4" => new(4, 4, 8, BlockEncoding.Bc4),
        "bc5" => new(4, 4, 16, BlockEncoding.Bc5),
        "bc6h-ufloat" => new(4, 4, 16, BlockEncoding.Bc6HUFloat),
        "bc6h-sfloat" => new(4, 4, 16, BlockEncoding.Bc6HSFloat),
        "bc7" => new(4, 4, 16, BlockEncoding.Bc7),
        "etc1" => new(4, 4, 8, BlockEncoding.Etc1),
        "etc2-rgb" => new(4, 4, 8, BlockEncoding.Etc2),
        "etc2-rgba1" => new(4, 4, 8, BlockEncoding.Etc2Punchthrough),
        "etc2-rgba" => new(4, 4, 16, BlockEncoding.Etc2Rgba),
        "eac-r11" => new(4, 4, 8, BlockEncoding.EacR),
        "eac-rg11" => new(4, 4, 16, BlockEncoding.EacRg),
        "atc-rgb" => new(4, 4, 8, BlockEncoding.Atc),
        "atc-rgba-explicit" => new(4, 4, 16, BlockEncoding.AtcExplicit),
        "atc-rgba-interpolated" => new(4, 4, 16, BlockEncoding.AtcInterpolated),
        "fxt1-rgb" => new(8, 4, 16, BlockEncoding.Fxt1),
        "pvrtc1-2-rgb" => new(8, 4, 8, BlockEncoding.Pvrtc1Rgb),
        "pvrtc1-2-rgba" => new(8, 4, 8, BlockEncoding.Pvrtc1Rgba),
        "pvrtc1-4-rgb" => new(4, 4, 8, BlockEncoding.Pvrtc1Rgb),
        "pvrtc1-4" => new(4, 4, 8, BlockEncoding.Pvrtc1Rgba),
        "pvrtc2-2" => new(8, 4, 8, BlockEncoding.Pvrtc2),
        "pvrtc2-4" => new(4, 4, 8, BlockEncoding.Pvrtc2),
        "uastc" => new(4, 4, 16, BlockEncoding.Uastc),
        _ when TryAstc(encoding, out int index, out bool hdr) =>
            new(Astc[index].Width, Astc[index].Height, 16, hdr ? BlockEncoding.AstcHdr : BlockEncoding.Astc),
        _ => throw new NotSupportedException($"Unknown fixed texture encoding '{encoding}'.")
    };
}

internal enum BlockEncoding
{
    Pixels, Bc1, Bc2, Bc3, Bc4, Bc5, Bc6HUFloat, Bc6HSFloat, Bc7,
    Etc1, Etc2, Etc2Punchthrough, Etc2Rgba, EacR, EacRg,
    Atc, AtcExplicit, AtcInterpolated, Fxt1, Pvrtc1Rgb, Pvrtc1Rgba, Pvrtc2,
    Astc, AstcHdr, Uastc
}
