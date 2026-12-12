// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Decoding.Colors;
using WindEngine.Textures.Decoding.Formats;
using WindEngine.Textures.Decoding.Bitmaps;

namespace WindEngine.Textures.Decoding.Codecs;

internal sealed class BptcTextureCoder
{
    private const int BlockSize = 4;
    private const int TexelsPerBlock = BlockSize * BlockSize;
    private const int BytesPerBlock = 16;

    private readonly BptcTransfer _transfer;

    public BptcTextureCoder(TextureFormat format)
    {
        if (!TryGetTransfer(format, out _transfer))
        {
            throw CreateUnsupportedFormatException(format);
        }

        Format = format;
    }

    public TextureFormat Format { get; }

    public int GetDefaultPitch(int width) => Format.GetRowByteCount(width);

    public int GetEncodedByteCount(int width, int height, int rowPitch)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var rowByteCount = GetDefaultPitch(width);
        if (rowPitch < rowByteCount)
        {
            throw new ArgumentOutOfRangeException(nameof(rowPitch), "Row pitch must be at least the packed block-row byte count.");
        }

        return checked(rowPitch * GetBlockCount(height));
    }

    public void Decode<TPixel>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        ValidateSourceLength(destination.Width, destination.Height, source, rowPitch);
        DecodeByTransfer(source, destination, rowPitch);
    }

    private void DecodeByTransfer<TPixel>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        switch (_transfer)
        {
            case BptcTransfer.Bc6HUFloat:
                DecodeBc6H<TPixel, Bc6HUFloatTransfer>(source, destination, rowPitch);
                return;
            case BptcTransfer.Bc6HSFloat:
                DecodeBc6H<TPixel, Bc6HSFloatTransfer>(source, destination, rowPitch);
                return;
            case BptcTransfer.Bc7UNorm:
                DecodeBc7<TPixel, Bc7UNormTransfer>(source, destination, rowPitch);
                return;
            case BptcTransfer.Bc7Srgb:
                DecodeBc7<TPixel, Bc7SrgbTransfer>(source, destination, rowPitch);
                return;
            default:
                throw CreateUnsupportedFormatException(Format);
        }
    }

    private static void DecodeBc6H<TPixel, TTransfer>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : IBc6HTransfer
    {
        var blockCountX = GetBlockCount(destination.Width);
        var blockCountY = GetBlockCount(destination.Height);
        var block = new InlineArray16<Rgba32Float>();

        var rowOffset = 0;
        for (var blockY = 0; blockY < blockCountY; blockY++)
        {
            var blockOffset = rowOffset;
            for (var blockX = 0; blockX < blockCountX; blockX++)
            {
                TTransfer.DecodeBlock(source.Slice(blockOffset, TTransfer.BytesPerBlock), block);
                StoreFloatBlock(block, blockX, blockY, destination);
                blockOffset = checked(blockOffset + TTransfer.BytesPerBlock);
            }

            rowOffset = checked(rowOffset + rowPitch);
        }
    }

    private static void DecodeBc7<TPixel, TTransfer>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : IBc7Transfer
    {
        var blockCountX = GetBlockCount(destination.Width);
        var blockCountY = GetBlockCount(destination.Height);
        var block = new InlineArray16<Rgba8UNorm>();

        var rowOffset = 0;
        for (var blockY = 0; blockY < blockCountY; blockY++)
        {
            var blockOffset = rowOffset;
            for (var blockX = 0; blockX < blockCountX; blockX++)
            {
                DecodeBc7Block(source.Slice(blockOffset, BytesPerBlock), block);
                StoreUNormBlock<TPixel, TTransfer>(block, blockX, blockY, destination);
                blockOffset = checked(blockOffset + BytesPerBlock);
            }

            rowOffset = checked(rowOffset + rowPitch);
        }
    }

    private interface IBc6HTransfer
    {
        static abstract int BytesPerBlock { get; }

        static abstract void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba32Float> destination);
    }

    private interface IBc7Transfer
    {
        static abstract TPixel FromStorage<TPixel>(Rgba8UNorm pixel) where TPixel : unmanaged, IPixel<TPixel>;
    }

    private readonly struct Bc6HUFloatTransfer : IBc6HTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba32Float> destination) =>
            DecodeBc6HBlock(source, signed: false, destination);
    }

    private readonly struct Bc6HSFloatTransfer : IBc6HTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba32Float> destination) =>
            DecodeBc6HBlock(source, signed: true, destination);
    }

    private readonly struct Bc7UNormTransfer : IBc7Transfer
    {

        public static TPixel FromStorage<TPixel>(Rgba8UNorm pixel) where TPixel : unmanaged, IPixel<TPixel> =>
            TPixel.FromRgba8UNorm(pixel);
    }

    private readonly struct Bc7SrgbTransfer : IBc7Transfer
    {

        public static TPixel FromStorage<TPixel>(Rgba8UNorm pixel) where TPixel : unmanaged, IPixel<TPixel> =>
            RgbaColorConversions.FromSrgbStorage<TPixel>(pixel);
    }

    private static void DecodeBc6HBlock(ReadOnlySpan<byte> source, bool signed, Span<Rgba32Float> destination)
    {
        var bit = new BptcBitReader(source);
        var mode = bit.Read(2);
        if ((mode & 2) != 0)
        {
            mode |= bit.Read(3) << 2;
        }

        var modeInfo = SBc6HModes[mode];
        if (modeInfo.EndpointBits == 0)
        {
            FillFloatBlock(new Rgba32Float(0f, 0f, 0f, 1f), destination);
            return;
        }

        var epR = new InlineArray4<int>();
        var epG = new InlineArray4<int>();
        var epB = new InlineArray4<int>();

        TransferBc6HEndpoints(mode, ref bit, epR, epG, epB);

        if (signed)
        {
            epR[0] = SignExtend(epR[0], modeInfo.EndpointBits);
            epG[0] = SignExtend(epG[0], modeInfo.EndpointBits);
            epB[0] = SignExtend(epB[0], modeInfo.EndpointBits);
        }

        var subsetCount = modeInfo.PartitionBits == 0 ? 1 : 2;
        var endpointCount = subsetCount * 2;
        for (var i = 1; i < endpointCount; i++)
        {
            if (signed || modeInfo.Transformed)
            {
                epR[i] = SignExtend(epR[i], modeInfo.DeltaBitsR);
                epG[i] = SignExtend(epG[i], modeInfo.DeltaBitsG);
                epB[i] = SignExtend(epB[i], modeInfo.DeltaBitsB);
            }

            if (modeInfo.Transformed)
            {
                var mask = (1 << modeInfo.EndpointBits) - 1;
                epR[i] = (epR[i] + epR[0]) & mask;
                epG[i] = (epG[i] + epG[0]) & mask;
                epB[i] = (epB[i] + epB[0]) & mask;

                if (signed)
                {
                    epR[i] = SignExtend(epR[i], modeInfo.EndpointBits);
                    epG[i] = SignExtend(epG[i], modeInfo.EndpointBits);
                    epB[i] = SignExtend(epB[i], modeInfo.EndpointBits);
                }
            }
        }

        for (var i = 0; i < endpointCount; i++)
        {
            epR[i] = UnquantizeBc6HEndpoint(epR[i], signed, modeInfo.EndpointBits);
            epG[i] = UnquantizeBc6HEndpoint(epG[i], signed, modeInfo.EndpointBits);
            epB[i] = UnquantizeBc6HEndpoint(epB[i], signed, modeInfo.EndpointBits);
        }

        var partitionSet = modeInfo.PartitionBits == 0 ? 0 : bit.Read(5);
        var indexBits = modeInfo.PartitionBits == 0 ? 4 : 3;
        var factors = SBptcFactors[indexBits - 2];

        for (var texel = 0; texel < TexelsPerBlock; texel++)
        {
            var subset = 0;
            var anchor = 0;
            if (modeInfo.PartitionBits != 0)
            {
                subset = (SBptcP2[partitionSet] >> texel) & 1;
                anchor = subset != 0 ? SBptcA2[partitionSet] : 0;
            }

            var readBits = indexBits - (texel == anchor ? 1 : 0);
            var index = bit.Read(readBits);
            var weight = factors[index];
            var endpoint = subset * 2;

            var red = InterpolateBc6HHalf(epR[endpoint], epR[endpoint + 1], weight, signed);
            var green = InterpolateBc6HHalf(epG[endpoint], epG[endpoint + 1], weight, signed);
            var blue = InterpolateBc6HHalf(epB[endpoint], epB[endpoint + 1], weight, signed);
            destination[texel] = new Rgba32Float(HalfBitsToSingle(red), HalfBitsToSingle(green), HalfBitsToSingle(blue), 1f);
        }
    }

    private static void DecodeBc7Block(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        var bit = new BptcBitReader(source);
        var mode = 0;
        while (mode < 8 && bit.Read(1) == 0)
        {
            mode++;
        }

        if (mode == 8)
        {
            FillUNormBlock(new Rgba8UNorm(0, 0, 0, 0), destination);
            return;
        }

        var modeInfo = SBc7Modes[mode];
        var modePBits = modeInfo.EndpointPBits != 0 ? modeInfo.EndpointPBits : modeInfo.SharedPBits;
        var partitionSet = bit.Read(modeInfo.PartitionBits);
        var rotationMode = bit.Read(modeInfo.RotationBits);
        var indexSelectionMode = bit.Read(modeInfo.IndexSelectionBits);

        var epR = new InlineArray6<int>();
        var epG = new InlineArray6<int>();
        var epB = new InlineArray6<int>();
        var epA = new InlineArray6<int>();

        for (var subset = 0; subset < modeInfo.SubsetCount; subset++)
        {
            epR[subset * 2] = bit.Read(modeInfo.ColorBits) << modePBits;
            epR[(subset * 2) + 1] = bit.Read(modeInfo.ColorBits) << modePBits;
        }

        for (var subset = 0; subset < modeInfo.SubsetCount; subset++)
        {
            epG[subset * 2] = bit.Read(modeInfo.ColorBits) << modePBits;
            epG[(subset * 2) + 1] = bit.Read(modeInfo.ColorBits) << modePBits;
        }

        for (var subset = 0; subset < modeInfo.SubsetCount; subset++)
        {
            epB[subset * 2] = bit.Read(modeInfo.ColorBits) << modePBits;
            epB[(subset * 2) + 1] = bit.Read(modeInfo.ColorBits) << modePBits;
        }

        if (modeInfo.AlphaBits == 0)
        {
            for (var i = 0; i < modeInfo.SubsetCount * 2; i++)
            {
                epA[i] = 255;
            }
        }
        else
        {
            for (var subset = 0; subset < modeInfo.SubsetCount; subset++)
            {
                epA[subset * 2] = bit.Read(modeInfo.AlphaBits) << modePBits;
                epA[(subset * 2) + 1] = bit.Read(modeInfo.AlphaBits) << modePBits;
            }
        }

        if (modePBits != 0)
        {
            for (var subset = 0; subset < modeInfo.SubsetCount; subset++)
            {
                var p0 = bit.Read(modePBits);
                var p1 = modeInfo.SharedPBits == 0 ? bit.Read(modePBits) : p0;
                ApplyBc7PBit(epR, subset, p0, p1);
                ApplyBc7PBit(epG, subset, p0, p1);
                ApplyBc7PBit(epB, subset, p0, p1);
                ApplyBc7PBit(epA, subset, p0, p1);
            }
        }

        var colorBits = modeInfo.ColorBits + modePBits;
        for (var subset = 0; subset < modeInfo.SubsetCount; subset++)
        {
            var endpoint = subset * 2;
            epR[endpoint] = ExpandQuantizedBc7(epR[endpoint], colorBits);
            epR[endpoint + 1] = ExpandQuantizedBc7(epR[endpoint + 1], colorBits);
            epG[endpoint] = ExpandQuantizedBc7(epG[endpoint], colorBits);
            epG[endpoint + 1] = ExpandQuantizedBc7(epG[endpoint + 1], colorBits);
            epB[endpoint] = ExpandQuantizedBc7(epB[endpoint], colorBits);
            epB[endpoint + 1] = ExpandQuantizedBc7(epB[endpoint + 1], colorBits);
        }

        if (modeInfo.AlphaBits != 0)
        {
            var alphaBits = modeInfo.AlphaBits + modePBits;
            for (var subset = 0; subset < modeInfo.SubsetCount; subset++)
            {
                var endpoint = subset * 2;
                epA[endpoint] = ExpandQuantizedBc7(epA[endpoint], alphaBits);
                epA[endpoint + 1] = ExpandQuantizedBc7(epA[endpoint + 1], alphaBits);
            }
        }

        var hasSecondaryIndices = modeInfo.IndexBits1 != 0;
        var factors0 = SBptcFactors[modeInfo.IndexBits0 - 2];
        var factors1 = SBptcFactors[(hasSecondaryIndices ? modeInfo.IndexBits1 : modeInfo.IndexBits0) - 2];
        var offset0 = 0;
        var offset1 = modeInfo.SubsetCount * ((16 * modeInfo.IndexBits0) - 1);

        for (var texel = 0; texel < TexelsPerBlock; texel++)
        {
            var subset = GetBc7Subset(modeInfo, partitionSet, texel);
            var anchor = GetBc7Anchor(modeInfo, partitionSet, subset);
            var isAnchor = texel == anchor;
            var bits0 = modeInfo.IndexBits0 - (isAnchor ? 1 : 0);
            var bits1 = hasSecondaryIndices ? modeInfo.IndexBits1 - (isAnchor ? 1 : 0) : 0;
            var index0 = bit.Peek(offset0, bits0);
            var index1 = hasSecondaryIndices ? bit.Peek(offset1, bits1) : index0;
            offset0 += bits0;
            offset1 += bits1;

            var colorIndex = indexSelectionMode == 1 ? index1 : index0;
            var alphaIndex = indexSelectionMode == 0 ? index1 : index0;
            var colorFactors = indexSelectionMode == 1 ? factors1 : factors0;
            var alphaFactors = indexSelectionMode == 0 ? factors1 : factors0;
            var colorWeight = colorFactors[colorIndex];
            var alphaWeight = alphaFactors[alphaIndex];
            var endpoint = subset * 2;

            var red = InterpolateByte(epR[endpoint], epR[endpoint + 1], colorWeight);
            var green = InterpolateByte(epG[endpoint], epG[endpoint + 1], colorWeight);
            var blue = InterpolateByte(epB[endpoint], epB[endpoint + 1], colorWeight);
            var alpha = InterpolateByte(epA[endpoint], epA[endpoint + 1], alphaWeight);

            switch (rotationMode)
            {
                case 1:
                    (alpha, red) = (red, alpha);
                    break;
                case 2:
                    (alpha, green) = (green, alpha);
                    break;
                case 3:
                    (alpha, blue) = (blue, alpha);
                    break;
            }

            destination[texel] = new Rgba8UNorm(
                (byte)red,
                (byte)green,
                (byte)blue,
                (byte)alpha);
        }
    }

    // The same bit-field layout packs and unpacks the scattered endpoint bits in each wire mode.
    private static void TransferBc6HEndpoints<TBits>(
        int mode,
        scoped ref TBits bit,
        scoped Span<int> epR,
        scoped Span<int> epG,
        scoped Span<int> epB) where TBits : IEndpointFields, allows ref struct
    {
        switch (mode)
        {
            case 0:
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 5);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 5);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 5);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 5);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epR[3], 5);
                bit.Field(ref epB[3], 1, 3);
                break;
            case 1:
                bit.Field(ref epG[2], 1, 5);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epG[3], 1, 5);
                bit.Field(ref epR[0], 7);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epG[0], 7);
                bit.Field(ref epB[2], 1, 5);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[0], 7);
                bit.Field(ref epB[3], 1, 3);
                bit.Field(ref epB[3], 1, 5);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epR[1], 6);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 6);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 6);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 6);
                bit.Field(ref epR[3], 6);
                break;
            case 2:
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 5);
                bit.Field(ref epR[0], 1, 10);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 4);
                bit.Field(ref epG[0], 1, 10);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 4);
                bit.Field(ref epB[0], 1, 10);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 5);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epR[3], 5);
                bit.Field(ref epB[3], 1, 3);
                break;
            case 3:
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 10);
                bit.Field(ref epG[1], 10);
                bit.Field(ref epB[1], 10);
                break;
            case 6:
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 4);
                bit.Field(ref epR[0], 1, 10);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 5);
                bit.Field(ref epG[0], 1, 10);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 4);
                bit.Field(ref epB[0], 1, 10);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 4);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epR[3], 4);
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[3], 1, 3);
                break;
            case 7:
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 9);
                bit.Field(ref epR[0], 1, 10);
                bit.Field(ref epG[1], 9);
                bit.Field(ref epG[0], 1, 10);
                bit.Field(ref epB[1], 9);
                bit.Field(ref epB[0], 1, 10);
                break;
            case 10:
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 4);
                bit.Field(ref epR[0], 1, 10);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 4);
                bit.Field(ref epG[0], 1, 10);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 5);
                bit.Field(ref epB[0], 1, 10);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 4);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epR[3], 4);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epB[3], 1, 3);
                break;
            case 11:
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 8);
                bit.Field(ref epR[0], 1, 11);
                bit.Field(ref epR[0], 1, 10);
                bit.Field(ref epG[1], 8);
                bit.Field(ref epG[0], 1, 11);
                bit.Field(ref epG[0], 1, 10);
                bit.Field(ref epB[1], 8);
                bit.Field(ref epB[0], 1, 11);
                bit.Field(ref epB[0], 1, 10);
                break;
            case 14:
                bit.Field(ref epR[0], 9);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epG[0], 9);
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[0], 9);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epR[1], 5);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 5);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 5);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 5);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epR[3], 5);
                bit.Field(ref epB[3], 1, 3);
                break;
            case 15:
                bit.Field(ref epR[0], 10);
                bit.Field(ref epG[0], 10);
                bit.Field(ref epB[0], 10);
                bit.Field(ref epR[1], 4);
                bit.Field(ref epR[0], 1, 15);
                bit.Field(ref epR[0], 1, 14);
                bit.Field(ref epR[0], 1, 13);
                bit.Field(ref epR[0], 1, 12);
                bit.Field(ref epR[0], 1, 11);
                bit.Field(ref epR[0], 1, 10);
                bit.Field(ref epG[1], 4);
                bit.Field(ref epG[0], 1, 15);
                bit.Field(ref epG[0], 1, 14);
                bit.Field(ref epG[0], 1, 13);
                bit.Field(ref epG[0], 1, 12);
                bit.Field(ref epG[0], 1, 11);
                bit.Field(ref epG[0], 1, 10);
                bit.Field(ref epB[1], 4);
                bit.Field(ref epB[0], 1, 15);
                bit.Field(ref epB[0], 1, 14);
                bit.Field(ref epB[0], 1, 13);
                bit.Field(ref epB[0], 1, 12);
                bit.Field(ref epB[0], 1, 11);
                bit.Field(ref epB[0], 1, 10);
                break;
            case 18:
                bit.Field(ref epR[0], 8);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epG[0], 8);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[0], 8);
                bit.Field(ref epB[3], 1, 3);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epR[1], 6);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 5);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 5);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 6);
                bit.Field(ref epR[3], 6);
                break;
            case 22:
                bit.Field(ref epR[0], 8);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epG[0], 8);
                bit.Field(ref epG[2], 1, 5);
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[0], 8);
                bit.Field(ref epG[3], 1, 5);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epR[1], 5);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 6);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 5);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 5);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epR[3], 5);
                bit.Field(ref epB[3], 1, 3);
                break;
            case 26:
                bit.Field(ref epR[0], 8);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epG[0], 8);
                bit.Field(ref epB[2], 1, 5);
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[0], 8);
                bit.Field(ref epB[3], 1, 5);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epR[1], 5);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 5);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 6);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 5);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epR[3], 5);
                bit.Field(ref epB[3], 1, 3);
                break;
            case 30:
                bit.Field(ref epR[0], 6);
                bit.Field(ref epG[3], 1, 4);
                bit.Field(ref epB[3], 1);
                bit.Field(ref epB[3], 1, 1);
                bit.Field(ref epB[2], 1, 4);
                bit.Field(ref epG[0], 6);
                bit.Field(ref epG[2], 1, 5);
                bit.Field(ref epB[2], 1, 5);
                bit.Field(ref epB[3], 1, 2);
                bit.Field(ref epG[2], 1, 4);
                bit.Field(ref epB[0], 6);
                bit.Field(ref epG[3], 1, 5);
                bit.Field(ref epB[3], 1, 3);
                bit.Field(ref epB[3], 1, 5);
                bit.Field(ref epB[3], 1, 4);
                bit.Field(ref epR[1], 6);
                bit.Field(ref epG[2], 4);
                bit.Field(ref epG[1], 6);
                bit.Field(ref epG[3], 4);
                bit.Field(ref epB[1], 6);
                bit.Field(ref epB[2], 4);
                bit.Field(ref epR[2], 6);
                bit.Field(ref epR[3], 6);
                break;
        }
    }

    private static int UnquantizeBc6HEndpoint(int value, bool signed, int bits)
    {
        if (signed)
        {
            if (bits >= 16 || value == 0)
            {
                return value;
            }

            var sign = value < 0;
            var magnitude = Math.Abs(value);
            var maxMagnitude = (1 << (bits - 1)) - 1;
            int unquantized;
            if (magnitude >= maxMagnitude)
            {
                unquantized = 0x7fff;
            }
            else
            {
                unquantized = ((magnitude << 15) + 0x4000) >> (bits - 1);
            }

            return sign ? -unquantized : unquantized;
        }

        if (bits >= 15 || value == 0)
        {
            return value;
        }

        var maxValue = (1 << bits) - 1;
        if (value == maxValue)
        {
            return 0xffff;
        }

        return ((value << 16) + 0x8000) >> bits;
    }

    private static ushort InterpolateBc6HHalf(int endpoint0, int endpoint1, int weight, bool signed)
    {
        var value = ((endpoint0 * (64 - weight)) + (endpoint1 * weight) + 32) >> 6;
        return FinishBc6HUnquantize(value, signed);
    }

    private static ushort FinishBc6HUnquantize(int value, bool signed)
    {
        if (!signed)
        {
            return (ushort)(((uint)Math.Max(0, value) * 31u) >> 6);
        }

        var sign = value < 0;
        var magnitude = Math.Abs(value);
        var halfMagnitude = (magnitude * 31) >> 5;
        return (ushort)(halfMagnitude | (sign && halfMagnitude != 0 ? 0x8000 : 0));
    }

    private static float HalfBitsToSingle(ushort bits) => (float)BitConverter.UInt16BitsToHalf(bits);

    private static int SignExtend(int value, int bits)
    {
        var shift = 32 - bits;
        return (value << shift) >> shift;
    }

    private static void ApplyBc7PBit(Span<int> endpoints, int subset, int p0, int p1)
    {
        endpoints[subset * 2] |= p0;
        endpoints[(subset * 2) + 1] |= p1;
    }

    private static int ExpandQuantizedBc7(int value, int bits)
    {
        if (bits >= 8)
        {
            return value & 0xff;
        }

        value <<= 8 - bits;
        return (value | (value >> bits)) & 0xff;
    }

    private static int GetBc7Subset(Bc7ModeInfo modeInfo, int partitionSet, int texel)
    {
        return modeInfo.SubsetCount switch
        {
            2 => (SBptcP2[partitionSet] >> texel) & 1,
            3 => (int)((SBptcP3[partitionSet] >> (texel * 2)) & 3),
            _ => 0
        };
    }

    private static int GetBc7Anchor(Bc7ModeInfo modeInfo, int partitionSet, int subset)
    {
        return modeInfo.SubsetCount switch
        {
            2 => subset == 0 ? 0 : SBptcA2[partitionSet],
            3 => subset == 0 ? 0 : SBptcA3[subset - 1, partitionSet],
            _ => 0
        };
    }

    private static int InterpolateByte(int endpoint0, int endpoint1, int weight) =>
        ((endpoint0 * (64 - weight)) + (endpoint1 * weight) + 32) >> 6;

    private static void StoreFloatBlock<TPixel>(
        ReadOnlySpan<Rgba32Float> block,
        int blockX,
        int blockY,
        BitmapView<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var originX = blockX * BlockSize;
        var originY = blockY * BlockSize;
        var blockOffset = 0;
        for (var y = 0; y < BlockSize; y++)
        {
            var destinationY = originY + y;
            if (destinationY >= destination.Height)
            {
                break;
            }

            var destinationRow = destination.GetRowSpan(destinationY);
            var destinationX = originX;
            var rowBlockOffset = blockOffset;
            for (var x = 0; x < BlockSize; x++)
            {
                if (destinationX >= destination.Width)
                {
                    break;
                }

                destinationRow[destinationX] = TPixel.FromRgba32Float(block[rowBlockOffset++]);
                destinationX++;
            }

            blockOffset += BlockSize;
        }
    }

    private static void StoreUNormBlock<TPixel, TTransfer>(
        ReadOnlySpan<Rgba8UNorm> block,
        int blockX,
        int blockY,
        BitmapView<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : IBc7Transfer
    {
        var originX = blockX * BlockSize;
        var originY = blockY * BlockSize;
        var blockOffset = 0;
        for (var y = 0; y < BlockSize; y++)
        {
            var destinationY = originY + y;
            if (destinationY >= destination.Height)
            {
                break;
            }

            var destinationRow = destination.GetRowSpan(destinationY);
            var destinationX = originX;
            var rowBlockOffset = blockOffset;
            for (var x = 0; x < BlockSize; x++)
            {
                if (destinationX >= destination.Width)
                {
                    break;
                }

                destinationRow[destinationX] = TTransfer.FromStorage<TPixel>(block[rowBlockOffset++]);
                destinationX++;
            }

            blockOffset += BlockSize;
        }
    }

    private static void FillFloatBlock(Rgba32Float color, Span<Rgba32Float> destination)
    {
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i] = color;
        }
    }

    private static void FillUNormBlock(Rgba8UNorm color, Span<Rgba8UNorm> destination)
    {
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i] = color;
        }
    }

    private void ValidateSourceLength(int width, int height, ReadOnlySpan<byte> source, int rowPitch)
    {
        var requiredBytes = GetEncodedByteCount(width, height, rowPitch);
        if (source.Length < requiredBytes)
        {
            throw new ArgumentException("Source span is too small for the encoded BPTC texture.", nameof(source));
        }
    }

    private static int GetBlockCount(int size) => (size + BlockSize - 1) / BlockSize;

    private static bool TryGetTransfer(TextureFormat format, out BptcTransfer transfer)
    {
        if (format == TextureFormats.Bc6HUFloat || format == TextureFormats.RgbBptcUFloat)
        {
            transfer = BptcTransfer.Bc6HUFloat;
            return true;
        }

        if (format == TextureFormats.Bc6HSFloat || format == TextureFormats.RgbBptcSFloat)
        {
            transfer = BptcTransfer.Bc6HSFloat;
            return true;
        }

        if (format == TextureFormats.Bc7UNorm || format == TextureFormats.RgbaBptcUNorm)
        {
            transfer = BptcTransfer.Bc7UNorm;
            return true;
        }

        if (format == TextureFormats.Bc7Srgb || format == TextureFormats.RgbaBptcSrgb)
        {
            transfer = BptcTransfer.Bc7Srgb;
            return true;
        }

        transfer = default;
        return false;
    }

    private static NotSupportedException CreateUnsupportedFormatException(TextureFormat format) =>
        new($"BPTC texture coder does not support texture format '{format.Name}'.");

    private interface IEndpointFields
    {
        void Field(scoped ref int value, int count, int shift = 0);
    }

    private struct BptcBitReader(ReadOnlySpan<byte> data) : IEndpointFields
    {
        private readonly UInt128 _bits = BinaryPrimitives.ReadUInt128LittleEndian(data);
        private int _position;

        public void Field(scoped ref int value, int count, int shift = 0) => value |= Read(count) << shift;

        public int Read(int count)
        {
            int value = Peek(0, count);
            _position += count;
            return value;
        }

        public readonly int Peek(int offset, int count) => (int)(_bits >> (_position + offset)) & ((1 << count) - 1);
    }

    private enum BptcTransfer
    {
        Bc6HUFloat,
        Bc6HSFloat,
        Bc7UNorm,
        Bc7Srgb
    }

    private readonly record struct Bc6HModeInfo(bool Transformed, int PartitionBits, int EndpointBits, int DeltaBitsR, int DeltaBitsG, int DeltaBitsB);

    private readonly record struct Bc7ModeInfo(
        int SubsetCount,
        int PartitionBits,
        int RotationBits,
        int IndexSelectionBits,
        int ColorBits,
        int AlphaBits,
        int EndpointPBits,
        int SharedPBits,
        int IndexBits0,
        int IndexBits1);

    private static readonly byte[][] SBptcFactors =
    [
        [0, 21, 43, 64, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        [0, 9, 18, 27, 37, 46, 55, 64, 0, 0, 0, 0, 0, 0, 0, 0],
        [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64],
    ];

    private static readonly ushort[] SBptcP2 =
    [
        0xcccc, 0x8888, 0xeeee, 0xecc8, 0xc880, 0xfeec, 0xfec8, 0xec80,
        0xc800, 0xffec, 0xfe80, 0xe800, 0xffe8, 0xff00, 0xfff0, 0xf000,
        0xf710, 0x008e, 0x7100, 0x08ce, 0x008c, 0x7310, 0x3100, 0x8cce,
        0x088c, 0x3110, 0x6666, 0x366c, 0x17e8, 0x0ff0, 0x718e, 0x399c,
        0xaaaa, 0xf0f0, 0x5a5a, 0x33cc, 0x3c3c, 0x55aa, 0x9696, 0xa55a,
        0x73ce, 0x13c8, 0x324c, 0x3bdc, 0x6996, 0xc33c, 0x9966, 0x0660,
        0x0272, 0x04e4, 0x4e40, 0x2720, 0xc936, 0x936c, 0x39c6, 0x639c,
        0x9336, 0x9cc6, 0x817e, 0xe718, 0xccf0, 0x0fcc, 0x7744, 0xee22,
    ];

    private static readonly byte[] SBptcA2 =
    [
        15, 15, 15, 15, 15, 15, 15, 15,
        15, 15, 15, 15, 15, 15, 15, 15,
        15, 2, 8, 2, 2, 8, 8, 15,
        2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15,
        2, 8, 2, 2, 2, 15, 15, 6,
        6, 2, 6, 8, 15, 15, 2, 2,
        15, 15, 15, 15, 15, 2, 2, 15,
    ];

    private static readonly uint[] SBptcP3 =
    [
        0xaa685050u, 0x6a5a5040u, 0x5a5a4200u, 0x5450a0a8u,
        0xa5a50000u, 0xa0a05050u, 0x5555a0a0u, 0x5a5a5050u,
        0xaa550000u, 0xaa555500u, 0xaaaa5500u, 0x90909090u,
        0x94949494u, 0xa4a4a4a4u, 0xa9a59450u, 0x2a0a4250u,
        0xa5945040u, 0x0a425054u, 0xa5a5a500u, 0x55a0a0a0u,
        0xa8a85454u, 0x6a6a4040u, 0xa4a45000u, 0x1a1a0500u,
        0x0050a4a4u, 0xaaa59090u, 0x14696914u, 0x69691400u,
        0xa08585a0u, 0xaa821414u, 0x50a4a450u, 0x6a5a0200u,
        0xa9a58000u, 0x5090a0a8u, 0xa8a09050u, 0x24242424u,
        0x00aa5500u, 0x24924924u, 0x24499224u, 0x50a50a50u,
        0x500aa550u, 0xaaaa4444u, 0x66660000u, 0xa5a0a5a0u,
        0x50a050a0u, 0x69286928u, 0x44aaaa44u, 0x66666600u,
        0xaa444444u, 0x54a854a8u, 0x95809580u, 0x96969600u,
        0xa85454a8u, 0x80959580u, 0xaa141414u, 0x96960000u,
        0xaaaa1414u, 0xa05050a0u, 0xa0a5a5a0u, 0x96000000u,
        0x40804080u, 0xa9a8a9a8u, 0xaaaaaa44u, 0x2a4a5254u,
    ];

    private static readonly byte[,] SBptcA3 =
    {
        {
            3, 3, 15, 15, 8, 3, 15, 15,
            8, 8, 6, 6, 6, 5, 3, 3,
            3, 3, 8, 15, 3, 3, 6, 10,
            5, 8, 8, 6, 8, 5, 15, 15,
            8, 15, 3, 5, 6, 10, 8, 15,
            15, 3, 15, 5, 15, 15, 15, 15,
            3, 15, 5, 5, 5, 8, 5, 10,
            5, 10, 8, 13, 15, 12, 3, 3,
        },
        {
            15, 8, 8, 3, 15, 15, 3, 8,
            15, 15, 15, 15, 15, 15, 15, 8,
            15, 8, 15, 3, 15, 8, 15, 8,
            3, 15, 6, 10, 15, 15, 10, 8,
            15, 3, 15, 10, 10, 8, 9, 10,
            6, 15, 8, 15, 3, 6, 6, 8,
            15, 3, 15, 15, 15, 15, 15, 15,
            15, 15, 15, 15, 3, 15, 15, 8,
        },
    };

    private static readonly Bc6HModeInfo[] SBc6HModes =
    [
        new(true, 5, 10, 5, 5, 5),
        new(true, 5, 7, 6, 6, 6),
        new(true, 5, 11, 5, 4, 4),
        new(false, 0, 10, 10, 10, 10),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(true, 5, 11, 4, 5, 4),
        new(true, 0, 11, 9, 9, 9),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(true, 5, 11, 4, 4, 5),
        new(true, 0, 12, 8, 8, 8),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(true, 5, 9, 5, 5, 5),
        new(true, 0, 16, 4, 4, 4),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(true, 5, 8, 6, 5, 5),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(true, 5, 8, 5, 6, 5),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(true, 5, 8, 5, 5, 6),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(false, 0, 0, 0, 0, 0),
        new(false, 5, 6, 6, 6, 6),
        new(false, 0, 0, 0, 0, 0),
    ];

    private static readonly Bc7ModeInfo[] SBc7Modes =
    [
        new(3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
        new(2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
        new(3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
        new(2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
        new(1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
        new(1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
        new(1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
        new(2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
    ];
}
