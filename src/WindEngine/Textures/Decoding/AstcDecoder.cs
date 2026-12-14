#if NETSTANDARD2_1
using UInt128 = WindEngine.Compatibility.TextureBlockBits;
using WindEngine.Compatibility;
#endif
// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class AstcDecoder
{
    private const int MaxTexelsPerBlock = 12 * 12;
    private const int MaxWeightValues = 64;
    private const ushort LnsOne = 0x7800;
    private static Rgba8 ErrorColor => new(255, 0, 255);

    internal static void DecodeBlock(ReadOnlySpan<byte> source, int width, int height, bool hdr, Span<Rgba8> destination)
    {
#if NETSTANDARD2_1
        var bits = TextureBlockBits.ReadLittleEndian(source);
#else
        var bits = BinaryPrimitives.ReadUInt128LittleEndian(source);
#endif
        if (!TryDecodeBlockInfo(bits, width, height, out var info))
        {
            destination.Fill(ErrorColor);
            return;
        }

        if (info.IsVoidExtent)
        {
            destination.Fill(hdr ? ReadHdrVoidExtent(source, info.VoidExtentIsHdr)
                : info.VoidExtentIsHdr ? ErrorColor : ReadVoidExtentUNorm(source));
            return;
        }

        var endpoints = new PartitionEndpoints();
        var weights0 = new IntTexelBlock();
        var weights1 = new IntTexelBlock();
        if (!DecodeEndpointPairs(bits, info, endpoints.AsSpan()) ||
            !DecodeWeights(bits, info, width, height, weights0.AsSpan(), weights1.AsSpan()))
        {
            destination.Fill(ErrorColor);
            return;
        }

        int i = 0;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++, i++)
        {
            var endpoint = endpoints[GetPartitionIndex(info.PartitionCount, info.PartitionIndex, x, y, width, height)];
            if (!hdr && (endpoint.RgbHdr || endpoint.AlphaHdr))
            {
                destination[i] = ErrorColor;
                continue;
            }
            int w = weights0[i], second = weights1[i];
            int red = info.DualPlaneChannel == 0 ? second : w;
            int green = info.DualPlaneChannel == 1 ? second : w;
            int blue = info.DualPlaneChannel == 2 ? second : w;
            int alpha = info.DualPlaneChannel == 3 ? second : w;
            destination[i] = hdr ? DecodeHdrTexel(endpoint, red, green, blue, alpha)
                : new Rgba8(InterpolateLdr(endpoint.R0, endpoint.R1, red), InterpolateLdr(endpoint.G0, endpoint.G1, green),
                    InterpolateLdr(endpoint.B0, endpoint.B1, blue), InterpolateLdr(endpoint.A0, endpoint.A1, alpha));
        }
    }

    private static byte InterpolateLdr(int a, int b, int weight) =>
        (byte)(Interpolate(a * 257, b * 257, weight) >> 8);

    private static Rgba8 DecodeHdrTexel(AstcEndpointPair endpoint, int redWeight, int greenWeight, int blueWeight, int alphaWeight)
    {
        var red = Interpolate(ExpandHdrEndpoint(endpoint.R0, endpoint.RgbHdr), ExpandHdrEndpoint(endpoint.R1, endpoint.RgbHdr), redWeight);
        var green = Interpolate(ExpandHdrEndpoint(endpoint.G0, endpoint.RgbHdr), ExpandHdrEndpoint(endpoint.G1, endpoint.RgbHdr), greenWeight);
        var blue = Interpolate(ExpandHdrEndpoint(endpoint.B0, endpoint.RgbHdr), ExpandHdrEndpoint(endpoint.B1, endpoint.RgbHdr), blueWeight);
        var alpha = Interpolate(ExpandHdrEndpoint(endpoint.A0, endpoint.AlphaHdr), ExpandHdrEndpoint(endpoint.A1, endpoint.AlphaHdr), alphaWeight);

        return new Rgba8(
            DecodeHdrLane(red, endpoint.RgbHdr),
            DecodeHdrLane(green, endpoint.RgbHdr),
            DecodeHdrLane(blue, endpoint.RgbHdr),
            DecodeHdrLane(alpha, endpoint.AlphaHdr));
    }

    private static int ExpandHdrEndpoint(int value, bool hdr) => hdr ? value : value * 257;

    private static byte DecodeHdrLane(int value, bool hdr) =>
        QuantizeHalf(hdr ? LnsToFloat16Bits(value) : (ushort)value, hdr);

    // ASTC HDR rounds to binary16 even for LDR endpoints before conversion to storage bytes.
    private static byte QuantizeHalf(ushort value, bool floatingPoint) =>
#if NETSTANDARD2_1
        Rgba8.Quantize(floatingPoint ? TextureHalf.ToSingle(value) : TextureHalf.RoundNormalized(value));
#else
        Rgba8.Quantize((float)(floatingPoint ? BitConverter.UInt16BitsToHalf(value) : (Half)(value / 65535f)));
#endif

    private static int Interpolate(int endpoint0, int endpoint1, int weight) =>
        ((endpoint0 * (64 - weight)) + (endpoint1 * weight) + 32) >> 6;

    private static bool DecodeEndpointPairs(UInt128 bits, AstcBlockInfo info, Span<AstcEndpointPair> endpoints)
    {
        Span<int> colorValues = stackalloc int[18];
        DecodeBiseValues(bits, info.ColorStartBit, info.ColorBitCount, info.ColorRange, info.ColorValueCount, colorValues);

        for (var i = 0; i < info.ColorValueCount; i++)
        {
            colorValues[i] = UnquantizeEndpointValue(colorValues[i], info.ColorRange);
        }

        var colorOffset = 0;
        for (var partition = 0; partition < info.PartitionCount; partition++)
        {
            var mode = info.GetEndpointMode(partition);
            var valueCount = GetEndpointValueCount(mode);
            if (colorOffset + valueCount > info.ColorValueCount)
            {
                return false;
            }

            endpoints[partition] = DecodeEndpointPair(mode, colorValues.Slice(colorOffset, valueCount));
            colorOffset += valueCount;
        }

        return colorOffset == info.ColorValueCount;
    }

    private static AstcEndpointPair DecodeEndpointPair(int mode, ReadOnlySpan<int> values)
    {
        return mode switch
        {
            0 => DecodeLdrLuminanceDirect(values),
            1 => DecodeLdrLuminanceBaseOffset(values),
            2 => DecodeHdrLuminanceLarge(values),
            3 => DecodeHdrLuminanceSmall(values),
            4 => DecodeLdrLuminanceAlphaDirect(values),
            5 => DecodeLdrLuminanceAlphaBaseOffset(values),
            6 => DecodeLdrRgbBaseScale(values),
            7 => DecodeHdrRgbBaseScale(values),
            8 => DecodeLdrRgbDirect(values),
            9 => DecodeLdrRgbBaseOffset(values),
            10 => DecodeLdrRgbBaseScaleAlpha(values),
            11 => DecodeHdrRgbDirect(values),
            12 => DecodeLdrRgbaDirect(values),
            13 => DecodeLdrRgbaBaseOffset(values),
            14 => DecodeHdrRgbDirectLdrAlpha(values),
            15 => DecodeHdrRgbaDirect(values),
            _ => default
        };
    }

    private static AstcEndpointPair DecodeLdrLuminanceDirect(ReadOnlySpan<int> v) =>
        LdrPair(BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,0), 255, BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,1), 255);

    private static AstcEndpointPair DecodeLdrLuminanceBaseOffset(ReadOnlySpan<int> v)
    {
        var low = (BclCompat.ReadAt(v,0) >> 2) | (BclCompat.ReadAt(v,1) & 0xC0);
        var high = Math.Min(low + (BclCompat.ReadAt(v,1) & 0x3F), 255);
        return LdrPair(low, low, low, 255, high, high, high, 255);
    }

    private static AstcEndpointPair DecodeLdrLuminanceAlphaDirect(ReadOnlySpan<int> v) =>
        LdrPair(BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,2), BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,3));

    private static AstcEndpointPair DecodeLdrLuminanceAlphaBaseOffset(ReadOnlySpan<int> v)
    {
        TransferPrecision(BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,0), out var deltaL, out var baseL);
        TransferPrecision(BclCompat.ReadAt(v,3), BclCompat.ReadAt(v,2), out var deltaA, out var baseA);
        return LdrPair(baseL, baseL, baseL, baseA, baseL + deltaL, baseL + deltaL, baseL + deltaL, baseA + deltaA);
    }

    private static AstcEndpointPair DecodeLdrRgbBaseScale(ReadOnlySpan<int> v) =>
        LdrPair((BclCompat.ReadAt(v,0) * BclCompat.ReadAt(v,3)) >> 8, (BclCompat.ReadAt(v,1) * BclCompat.ReadAt(v,3)) >> 8, (BclCompat.ReadAt(v,2) * BclCompat.ReadAt(v,3)) >> 8, 255, BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,2), 255);

    private static AstcEndpointPair DecodeLdrRgbDirect(ReadOnlySpan<int> v)
    {
        if (BclCompat.ReadAt(v,1) + BclCompat.ReadAt(v,3) + BclCompat.ReadAt(v,5) < BclCompat.ReadAt(v,0) + BclCompat.ReadAt(v,2) + BclCompat.ReadAt(v,4))
        {
            return LdrPair((BclCompat.ReadAt(v,1) + BclCompat.ReadAt(v,5)) >> 1, (BclCompat.ReadAt(v,3) + BclCompat.ReadAt(v,5)) >> 1, BclCompat.ReadAt(v,5), 255, (BclCompat.ReadAt(v,0) + BclCompat.ReadAt(v,4)) >> 1, (BclCompat.ReadAt(v,2) + BclCompat.ReadAt(v,4)) >> 1, BclCompat.ReadAt(v,4), 255);
        }

        return LdrPair(BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,2), BclCompat.ReadAt(v,4), 255, BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,3), BclCompat.ReadAt(v,5), 255);
    }

    private static AstcEndpointPair DecodeLdrRgbBaseOffset(ReadOnlySpan<int> v)
    {
        TransferPrecision(BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,0), out var deltaR, out var baseR);
        TransferPrecision(BclCompat.ReadAt(v,3), BclCompat.ReadAt(v,2), out var deltaG, out var baseG);
        TransferPrecision(BclCompat.ReadAt(v,5), BclCompat.ReadAt(v,4), out var deltaB, out var baseB);

        if (deltaR + deltaG + deltaB < 0)
        {
            return LdrPair((baseR + deltaR + baseB + deltaB) >> 1, (baseG + deltaG + baseB + deltaB) >> 1, baseB + deltaB, 255, (baseR + baseB) >> 1, (baseG + baseB) >> 1, baseB, 255);
        }

        return LdrPair(baseR, baseG, baseB, 255, baseR + deltaR, baseG + deltaG, baseB + deltaB, 255);
    }

    private static AstcEndpointPair DecodeLdrRgbBaseScaleAlpha(ReadOnlySpan<int> v) =>
        LdrPair((BclCompat.ReadAt(v,0) * BclCompat.ReadAt(v,3)) >> 8, (BclCompat.ReadAt(v,1) * BclCompat.ReadAt(v,3)) >> 8, (BclCompat.ReadAt(v,2) * BclCompat.ReadAt(v,3)) >> 8, BclCompat.ReadAt(v,4), BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,2), BclCompat.ReadAt(v,5));

    private static AstcEndpointPair DecodeLdrRgbaDirect(ReadOnlySpan<int> v)
    {
        if (BclCompat.ReadAt(v,1) + BclCompat.ReadAt(v,3) + BclCompat.ReadAt(v,5) < BclCompat.ReadAt(v,0) + BclCompat.ReadAt(v,2) + BclCompat.ReadAt(v,4))
        {
            return LdrPair((BclCompat.ReadAt(v,1) + BclCompat.ReadAt(v,5)) >> 1, (BclCompat.ReadAt(v,3) + BclCompat.ReadAt(v,5)) >> 1, BclCompat.ReadAt(v,5), BclCompat.ReadAt(v,7), (BclCompat.ReadAt(v,0) + BclCompat.ReadAt(v,4)) >> 1, (BclCompat.ReadAt(v,2) + BclCompat.ReadAt(v,4)) >> 1, BclCompat.ReadAt(v,4), BclCompat.ReadAt(v,6));
        }

        return LdrPair(BclCompat.ReadAt(v,0), BclCompat.ReadAt(v,2), BclCompat.ReadAt(v,4), BclCompat.ReadAt(v,6), BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,3), BclCompat.ReadAt(v,5), BclCompat.ReadAt(v,7));
    }

    private static AstcEndpointPair DecodeLdrRgbaBaseOffset(ReadOnlySpan<int> v)
    {
        TransferPrecision(BclCompat.ReadAt(v,1), BclCompat.ReadAt(v,0), out var deltaR, out var baseR);
        TransferPrecision(BclCompat.ReadAt(v,3), BclCompat.ReadAt(v,2), out var deltaG, out var baseG);
        TransferPrecision(BclCompat.ReadAt(v,5), BclCompat.ReadAt(v,4), out var deltaB, out var baseB);
        TransferPrecision(BclCompat.ReadAt(v,7), BclCompat.ReadAt(v,6), out var deltaA, out var baseA);

        if (deltaR + deltaG + deltaB < 0)
        {
            return LdrPair((baseR + deltaR + baseB + deltaB) >> 1, (baseG + deltaG + baseB + deltaB) >> 1, baseB + deltaB, baseA + deltaA, (baseR + baseB) >> 1, (baseG + baseB) >> 1, baseB, baseA);
        }

        return LdrPair(baseR, baseG, baseB, baseA, baseR + deltaR, baseG + deltaG, baseB + deltaB, baseA + deltaA);
    }

    private static AstcEndpointPair DecodeHdrLuminanceLarge(ReadOnlySpan<int> v)
    {
        int y0;
        int y1;
        if (BclCompat.ReadAt(v,1) >= BclCompat.ReadAt(v,0))
        {
            y0 = BclCompat.ReadAt(v,0) << 4;
            y1 = BclCompat.ReadAt(v,1) << 4;
        }
        else
        {
            y0 = (BclCompat.ReadAt(v,1) << 4) + 8;
            y1 = (BclCompat.ReadAt(v,0) << 4) - 8;
        }

        return HdrPair(y0 << 4, y0 << 4, y0 << 4, LnsOne, y1 << 4, y1 << 4, y1 << 4, LnsOne, alphaHdr: true);
    }

    private static AstcEndpointPair DecodeHdrLuminanceSmall(ReadOnlySpan<int> v)
    {
        int y0;
        int y1;
        if ((BclCompat.ReadAt(v,0) & 0x80) != 0)
        {
            y0 = ((BclCompat.ReadAt(v,1) & 0xE0) << 4) | ((BclCompat.ReadAt(v,0) & 0x7F) << 2);
            y1 = (BclCompat.ReadAt(v,1) & 0x1F) << 2;
        }
        else
        {
            y0 = ((BclCompat.ReadAt(v,1) & 0xF0) << 4) | ((BclCompat.ReadAt(v,0) & 0x7F) << 1);
            y1 = (BclCompat.ReadAt(v,1) & 0x0F) << 1;
        }

        y1 = Math.Min(y0 + y1, 0xFFF);
        return HdrPair(y0 << 4, y0 << 4, y0 << 4, LnsOne, y1 << 4, y1 << 4, y1 << 4, LnsOne, alphaHdr: true);
    }

    private static AstcEndpointPair DecodeHdrRgbBaseScale(ReadOnlySpan<int> v)
    {
        var modeValue = ((BclCompat.ReadAt(v,0) & 0xC0) >> 6) | (((BclCompat.ReadAt(v,1) & 0x80) >> 7) << 2) | (((BclCompat.ReadAt(v,2) & 0x80) >> 7) << 3);

        int majorComponent;
        int mode;
        if ((modeValue & 0xC) != 0xC)
        {
            majorComponent = modeValue >> 2;
            mode = modeValue & 3;
        }
        else if (modeValue != 0xF)
        {
            majorComponent = modeValue & 3;
            mode = 4;
        }
        else
        {
            majorComponent = 0;
            mode = 5;
        }

        var red = BclCompat.ReadAt(v,0) & 0x3F;
        var green = BclCompat.ReadAt(v,1) & 0x1F;
        var blue = BclCompat.ReadAt(v,2) & 0x1F;
        var scale = BclCompat.ReadAt(v,3) & 0x1F;
        var oneHot = 1 << mode;

        AddBitIf(ref green, oneHot, 0x30, (BclCompat.ReadAt(v,1) >> 6) & 1, 6);
        AddBitIf(ref green, oneHot, 0x3A, (BclCompat.ReadAt(v,1) >> 5) & 1, 5);
        AddBitIf(ref blue, oneHot, 0x30, (BclCompat.ReadAt(v,2) >> 6) & 1, 6);
        AddBitIf(ref blue, oneHot, 0x3A, (BclCompat.ReadAt(v,2) >> 5) & 1, 5);
        AddBitIf(ref scale, oneHot, 0x3D, (BclCompat.ReadAt(v,3) >> 5) & 1, 5);
        AddBitIf(ref scale, oneHot, 0x2D, (BclCompat.ReadAt(v,3) >> 6) & 1, 6);
        AddBitIf(ref scale, oneHot, 0x04, (BclCompat.ReadAt(v,3) >> 7) & 1, 7);
        AddBitIf(ref red, oneHot, 0x3B, (BclCompat.ReadAt(v,3) >> 7) & 1, 6);
        AddBitIf(ref red, oneHot, 0x04, (BclCompat.ReadAt(v,2) >> 5) & 1, 6);
        AddBitIf(ref red, oneHot, 0x10, (BclCompat.ReadAt(v,3) >> 6) & 1, 7);
        AddBitIf(ref red, oneHot, 0x0F, (BclCompat.ReadAt(v,2) >> 6) & 1, 7);
        AddBitIf(ref red, oneHot, 0x05, (BclCompat.ReadAt(v,1) >> 5) & 1, 8);
        AddBitIf(ref red, oneHot, 0x0A, (BclCompat.ReadAt(v,1) >> 6) & 1, 8);
        AddBitIf(ref red, oneHot, 0x05, (BclCompat.ReadAt(v,1) >> 6) & 1, 9);
        AddBitIf(ref red, oneHot, 0x02, (BclCompat.ReadAt(v,3) >> 5) & 1, 9);
        AddBitIf(ref red, oneHot, 0x01, (BclCompat.ReadAt(v,2) >> 5) & 1, 10);
        AddBitIf(ref red, oneHot, 0x02, (BclCompat.ReadAt(v,3) >> 6) & 1, 10);

        var shift = mode switch
        {
            0 or 1 => 1,
            2 => 2,
            3 => 3,
            4 => 4,
            _ => 5
        };

        red <<= shift;
        green <<= shift;
        blue <<= shift;
        scale <<= shift;

        if (mode != 5)
        {
            green = red - green;
            blue = red - blue;
        }

        return HdrRgbPairWithComponentSwap(
            Math.Max(red - scale, 0),
            Math.Max(green - scale, 0),
            Math.Max(blue - scale, 0),
            Math.Max(red, 0),
            Math.Max(green, 0),
            Math.Max(blue, 0),
            majorComponent);
    }

    private static AstcEndpointPair DecodeHdrRgbDirect(ReadOnlySpan<int> v)
    {
        var modeValue = ((BclCompat.ReadAt(v,1) & 0x80) >> 7) | (((BclCompat.ReadAt(v,2) & 0x80) >> 7) << 1) | (((BclCompat.ReadAt(v,3) & 0x80) >> 7) << 2);
        var majorComponent = ((BclCompat.ReadAt(v,4) & 0x80) >> 7) | (((BclCompat.ReadAt(v,5) & 0x80) >> 7) << 1);

        if (majorComponent == 3)
        {
            return HdrPair(BclCompat.ReadAt(v,0) << 8, BclCompat.ReadAt(v,2) << 8, (BclCompat.ReadAt(v,4) & 0x7F) << 9, LnsOne, BclCompat.ReadAt(v,1) << 8, BclCompat.ReadAt(v,3) << 8, (BclCompat.ReadAt(v,5) & 0x7F) << 9, LnsOne, alphaHdr: true);
        }

        var a = BclCompat.ReadAt(v,0) | ((BclCompat.ReadAt(v,1) & 0x40) << 2);
        var b0 = BclCompat.ReadAt(v,2) & 0x3F;
        var b1 = BclCompat.ReadAt(v,3) & 0x3F;
        var c = BclCompat.ReadAt(v,1) & 0x3F;
        var d0 = BclCompat.ReadAt(v,4) & 0x7F;
        var d1 = BclCompat.ReadAt(v,5) & 0x7F;
        var oneHot = 1 << modeValue;

        AddBitIf(ref a, oneHot, 0xA4, (BclCompat.ReadAt(v,2) >> 6) & 1, 9);
        AddBitIf(ref a, oneHot, 0x08, (BclCompat.ReadAt(v,4) >> 6) & 1, 9);
        AddBitIf(ref a, oneHot, 0x50, (BclCompat.ReadAt(v,4) >> 5) & 1, 9);
        AddBitIf(ref a, oneHot, 0x50, (BclCompat.ReadAt(v,5) >> 5) & 1, 10);
        AddBitIf(ref a, oneHot, 0xA0, (BclCompat.ReadAt(v,3) >> 6) & 1, 10);
        AddBitIf(ref a, oneHot, 0xC0, (BclCompat.ReadAt(v,4) >> 6) & 1, 11);
        AddBitIf(ref c, oneHot, 0x04, (BclCompat.ReadAt(v,3) >> 6) & 1, 6);
        AddBitIf(ref c, oneHot, 0xE8, (BclCompat.ReadAt(v,5) >> 6) & 1, 6);
        AddBitIf(ref c, oneHot, 0x20, (BclCompat.ReadAt(v,4) >> 6) & 1, 7);

        if ((oneHot & 0x5B) != 0)
        {
            b0 |= ((BclCompat.ReadAt(v,2) >> 6) & 1) << 6;
            b1 |= ((BclCompat.ReadAt(v,3) >> 6) & 1) << 6;
        }

        if ((oneHot & 0x12) != 0)
        {
            b0 |= ((BclCompat.ReadAt(v,4) >> 6) & 1) << 7;
            b1 |= ((BclCompat.ReadAt(v,5) >> 6) & 1) << 7;
        }

        if ((oneHot & 0xAF) != 0)
        {
            d0 |= ((BclCompat.ReadAt(v,4) >> 5) & 1) << 5;
            d1 |= ((BclCompat.ReadAt(v,5) >> 5) & 1) << 5;
        }

        if ((oneHot & 0x05) != 0)
        {
            d0 |= ((BclCompat.ReadAt(v,4) >> 6) & 1) << 6;
            d1 |= ((BclCompat.ReadAt(v,5) >> 6) & 1) << 6;
        }

        var deltaBits = modeValue switch
        {
            0 or 2 => 7,
            4 or 6 => 5,
            _ => 6
        };
        d0 = SignExtend(d0, deltaBits);
        d1 = SignExtend(d1, deltaBits);

        var valueShift = (modeValue >> 1) ^ 3;
        a = SafeLeftShift(a, valueShift);
        b0 = SafeLeftShift(b0, valueShift);
        b1 = SafeLeftShift(b1, valueShift);
        c = SafeLeftShift(c, valueShift);
        d0 = SafeLeftShift(d0, valueShift);
        d1 = SafeLeftShift(d1, valueShift);

        return HdrRgbPairWithComponentSwap(
            Math.Clamp(a - c, 0, 0xFFF),
            Math.Clamp(a - b0 - c - d0, 0, 0xFFF),
            Math.Clamp(a - b1 - c - d1, 0, 0xFFF),
            Math.Clamp(a, 0, 0xFFF),
            Math.Clamp(a - b0, 0, 0xFFF),
            Math.Clamp(a - b1, 0, 0xFFF),
            majorComponent);
    }

    private static AstcEndpointPair DecodeHdrRgbDirectLdrAlpha(ReadOnlySpan<int> v)
    {
        var rgb = DecodeHdrRgbDirect(v);
        rgb.A0 = BclCompat.ReadAt(v,6);
        rgb.A1 = BclCompat.ReadAt(v,7);
        rgb.AlphaHdr = false;
        return rgb;
    }

    private static AstcEndpointPair DecodeHdrRgbaDirect(ReadOnlySpan<int> v)
    {
        var rgba = DecodeHdrRgbDirect(v);
        UnpackHdrAlpha(BclCompat.ReadAt(v,6), BclCompat.ReadAt(v,7), out rgba.A0, out rgba.A1);
        rgba.AlphaHdr = true;
        return rgba;
    }

    private static void UnpackHdrAlpha(int v6, int v7, out int low, out int high)
    {
        var mode = ((v6 >> 7) & 1) | ((v7 >> 6) & 2);
        v6 &= 0x7F;
        v7 &= 0x7F;

        int a0;
        int a1;
        if (mode == 3)
        {
            a0 = v6 << 5;
            a1 = v7 << 5;
        }
        else
        {
            v6 |= (v7 << (mode + 1)) & 0x780;
            v7 &= 0x3F >> mode;
            v7 ^= 32 >> mode;
            v7 -= 32 >> mode;
            v6 <<= 4 - mode;
            v7 = SafeLeftShift(v7, 4 - mode);
            a0 = v6;
            a1 = Math.Clamp(v6 + v7, 0, 0xFFF);
        }

        low = Math.Clamp(a0, 0, 0xFFF) << 4;
        high = Math.Clamp(a1, 0, 0xFFF) << 4;
    }

    private static AstcEndpointPair HdrRgbPairWithComponentSwap(int red0, int green0, int blue0, int red1, int green1, int blue1, int majorComponent)
    {
        switch (majorComponent)
        {
            case 1:
                (red0, green0) = (green0, red0);
                (red1, green1) = (green1, red1);
                break;
            case 2:
                (red0, blue0) = (blue0, red0);
                (red1, blue1) = (blue1, red1);
                break;
        }

        return HdrPair(red0 << 4, green0 << 4, blue0 << 4, LnsOne, red1 << 4, green1 << 4, blue1 << 4, LnsOne, alphaHdr: true);
    }

    private static AstcEndpointPair LdrPair(int r0, int g0, int b0, int a0, int r1, int g1, int b1, int a1) => new()
    {
        R0 = ClampToByte(r0),
        G0 = ClampToByte(g0),
        B0 = ClampToByte(b0),
        A0 = ClampToByte(a0),
        R1 = ClampToByte(r1),
        G1 = ClampToByte(g1),
        B1 = ClampToByte(b1),
        A1 = ClampToByte(a1)
    };

    private static AstcEndpointPair HdrPair(int r0, int g0, int b0, int a0, int r1, int g1, int b1, int a1, bool alphaHdr) => new()
    {
        R0 = Math.Clamp(r0, 0, 0xFFFF),
        G0 = Math.Clamp(g0, 0, 0xFFFF),
        B0 = Math.Clamp(b0, 0, 0xFFFF),
        A0 = Math.Clamp(a0, 0, 0xFFFF),
        R1 = Math.Clamp(r1, 0, 0xFFFF),
        G1 = Math.Clamp(g1, 0, 0xFFFF),
        B1 = Math.Clamp(b1, 0, 0xFFFF),
        A1 = Math.Clamp(a1, 0, 0xFFFF),
        RgbHdr = true,
        AlphaHdr = alphaHdr
    };

    private static byte ClampToByte(int value) => (byte)Math.Clamp(value, 0, 255);

    private static void TransferPrecision(int aSource, int bSource, out int a, out int b)
    {
        a = aSource >> 1;
        b = (bSource >> 1) | (aSource & 0x80);
        a &= 0x3F;
        if ((a & 0x20) != 0)
        {
            a -= 0x40;
        }
    }

    private static void AddBitIf(ref int target, int oneHotMode, int modeMask, int bit, int shift)
    {
        if ((oneHotMode & modeMask) != 0)
        {
            target |= bit << shift;
        }
    }

    private static int SignExtend(int value, int bits)
    {
        var shift = 32 - bits;
        return (value << shift) >> shift;
    }

    private static int SafeLeftShift(int value, int shift) => (int)((uint)value << shift);

    private static bool DecodeWeights(UInt128 bits, AstcBlockInfo info, int blockWidth, int blockHeight, Span<int> texelWeights0, Span<int> texelWeights1)
    {
        var gridSize = info.WeightWidth * info.WeightHeight;
        var rawWeightCount = info.DualPlane ? gridSize * 2 : gridSize;
        if (rawWeightCount > MaxWeightValues)
        {
            return false;
        }

        var rawWeights = new IntWeightBlock();
        var gridWeights0 = new IntWeightBlock();
        var gridWeights1 = new IntWeightBlock();
        DecodeBiseWeights(bits, info.WeightBitCount, info.WeightRange, rawWeightCount, rawWeights.AsSpan());

        if (info.DualPlane)
        {
            for (var i = 0; i < gridSize; i++)
            {
                gridWeights0[i] = UnquantizeWeight(rawWeights[i * 2], info.WeightRange);
                gridWeights1[i] = UnquantizeWeight(rawWeights[(i * 2) + 1], info.WeightRange);
            }
        }
        else
        {
            for (var i = 0; i < gridSize; i++)
            {
                gridWeights0[i] = UnquantizeWeight(rawWeights[i], info.WeightRange);
            }
        }

        InfillWeights(gridWeights0.AsReadOnlySpan(), info.WeightWidth, info.WeightHeight, blockWidth, blockHeight, texelWeights0);
        if (info.DualPlane)
        {
            InfillWeights(gridWeights1.AsReadOnlySpan(), info.WeightWidth, info.WeightHeight, blockWidth, blockHeight, texelWeights1);
        }

        return true;
    }

    private static void InfillWeights(ReadOnlySpan<int> gridWeights, int gridWidth, int gridHeight, int blockWidth, int blockHeight, Span<int> texelWeights)
    {
        if (gridWidth == blockWidth && gridHeight == blockHeight)
        {
            gridWeights[..(blockWidth * blockHeight)].CopyTo(texelWeights);
            return;
        }

        var ds = (1024 + (blockWidth / 2)) / (blockWidth - 1);
        var dt = (1024 + (blockHeight / 2)) / (blockHeight - 1);
        var texelIndex = 0;
        for (var y = 0; y < blockHeight; y++)
        {
            var ct = dt * y;
            var gt = ((ct * (gridHeight - 1)) + 32) >> 6;
            var jt = gt >> 4;
            var ft = gt & 0xF;
            for (var x = 0; x < blockWidth; x++)
            {
                var cs = ds * x;
                var gs = ((cs * (gridWidth - 1)) + 32) >> 6;
                var js = gs >> 4;
                var fs = gs & 0xF;

                var p00 = GetGridWeight(gridWeights, gridWidth, gridHeight, js, jt);
                var p01 = GetGridWeight(gridWeights, gridWidth, gridHeight, js + 1, jt);
                var p10 = GetGridWeight(gridWeights, gridWidth, gridHeight, js, jt + 1);
                var p11 = GetGridWeight(gridWeights, gridWidth, gridHeight, js + 1, jt + 1);

                var factor11 = ((fs * ft) + 8) >> 4;
                var factor10 = ft - factor11;
                var factor01 = fs - factor11;
                var factor00 = 16 - fs - ft + factor11;
                var weight = (8
                    + (p00 * factor00)
                    + (p01 * factor01)
                    + (p10 * factor10)
                    + (p11 * factor11)) >> 4;

                texelWeights[texelIndex++] = weight;
            }
        }
    }

    private static int GetGridWeight(ReadOnlySpan<int> gridWeights, int gridWidth, int gridHeight, int x, int y) =>
        x >= gridWidth || y >= gridHeight ? 0 : BclCompat.ReadAt(gridWeights,(y * gridWidth) + x);

    private static bool TryDecodeBlockInfo(UInt128 bits, int blockWidth, int blockHeight, out AstcBlockInfo info)
    {
        var lowBits = (ulong)bits;
        if ((lowBits & 0x1FFUL) == 0x1FC)
        {
            if (GetBits(bits, 10, 2) != 0x3)
            {
                info = default;
                return false;
            }

            var lowS = (int)GetBits(bits, 12, 13);
            var highS = (int)GetBits(bits, 25, 13);
            var lowT = (int)GetBits(bits, 38, 13);
            var highT = (int)GetBits(bits, 51, 13);
            var allOnes = lowS == 0x1FFF && highS == 0x1FFF && lowT == 0x1FFF && highT == 0x1FFF;
            if (!allOnes && (lowS >= highS || lowT >= highT))
            {
                info = default;
                return false;
            }
            info = new AstcBlockInfo
            {
                IsVoidExtent = true,
                VoidExtentIsHdr = ((lowBits >> 9) & 1) != 0
            };
            return true;
        }

        if (!TryDecodeWeightGrid(lowBits, out var weightWidth, out var weightHeight, out var weightRange, out var widthA6HeightB6))
        {
            info = default;
            return false;
        }

        if (weightWidth > blockWidth || weightHeight > blockHeight)
        {
            info = default;
            return false;
        }

        var dualPlane = !widthA6HeightB6 && ((lowBits >> 10) & 1) != 0;
        var partitionCount = 1 + (int)((lowBits >> 11) & 0x3);
        var weightValueCount = weightWidth * weightHeight * (dualPlane ? 2 : 1);
        if (weightValueCount > MaxWeightValues || (dualPlane && partitionCount == 4))
        {
            info = default;
            return false;
        }

        var weightBitCount = GetBiseBitCount(weightValueCount, weightRange);
        if (weightBitCount is < 24 or > 96)
        {
            info = default;
            return false;
        }

        var endpointModes = new PartitionModes();
        var colorValueCount = DecodeEndpointModes(bits, lowBits, partitionCount, weightBitCount, endpointModes.AsSpan(), out var extraCemBits);
        if (colorValueCount is < 1 or > 18)
        {
            info = default;
            return false;
        }

        var dualPlaneBitStart = 128 - weightBitCount - extraCemBits;
        if (dualPlane)
        {
            dualPlaneBitStart -= 2;
        }

        var colorStartBit = partitionCount == 1 ? 17 : 29;
        var maxColorBits = dualPlaneBitStart - colorStartBit;
        if (!TryFitColorRange(colorValueCount, maxColorBits, out var colorRange, out var colorBitCount))
        {
            info = default;
            return false;
        }

        info = new AstcBlockInfo
        {
            WeightWidth = weightWidth,
            WeightHeight = weightHeight,
            WeightRange = weightRange,
            WeightBitCount = weightBitCount,
            PartitionCount = partitionCount,
            PartitionIndex = partitionCount == 1 ? 0 : (int)GetBits(bits, 13, 10),
            DualPlane = dualPlane,
            DualPlaneChannel = dualPlane ? (int)GetBits(bits, dualPlaneBitStart, 2) : -1,
            ColorStartBit = colorStartBit,
            ColorBitCount = colorBitCount,
            ColorRange = colorRange,
            ColorValueCount = colorValueCount,
            EndpointMode0 = endpointModes[0],
            EndpointMode1 = endpointModes[1],
            EndpointMode2 = endpointModes[2],
            EndpointMode3 = endpointModes[3]
        };
        return true;
    }

    private static bool TryDecodeWeightGrid(ulong lowBits, out int width, out int height, out int range, out bool widthA6HeightB6)
    {
        widthA6HeightB6 = false;
        uint rangeSelector;

        if ((lowBits & 0x3) != 0)
        {
            var modeBits = (int)((lowBits >> 2) & 0x3);
            var a = (int)((lowBits >> 5) & 0x3);
            var b = (int)((lowBits >> 7) & 0x3);
            switch (modeBits)
            {
                case 0:
                    width = b + 4;
                    height = a + 2;
                    break;
                case 1:
                    width = b + 8;
                    height = a + 2;
                    break;
                case 2:
                    width = a + 2;
                    height = b + 8;
                    break;
                default:
                    if (((lowBits >> 8) & 1) != 0)
                    {
                        width = (b & 1) + 2;
                        height = a + 2;
                    }
                    else
                    {
                        width = a + 2;
                        height = (b & 1) + 6;
                    }

                    break;
            }

            rangeSelector = (uint)(((lowBits >> 4) & 1) | ((lowBits & 0x3) << 1));
        }
        else
        {
            if ((lowBits & 0xF) == 0)
            {
                width = 0;
                height = 0;
                range = 0;
                return false;
            }

            var a = (int)((lowBits >> 5) & 0x3);
            var b = (int)((lowBits >> 9) & 0x3);
            switch ((int)((lowBits >> 7) & 0x3))
            {
                case 0:
                    width = 12;
                    height = a + 2;
                    break;
                case 1:
                    width = a + 2;
                    height = 12;
                    break;
                case 2:
                    width = a + 6;
                    height = b + 6;
                    widthA6HeightB6 = true;
                    break;
                default:
                    if (a == 0)
                    {
                        width = 6;
                        height = 10;
                    }
                    else if (a == 1)
                    {
                        width = 10;
                        height = 6;
                    }
                    else
                    {
                        width = 0;
                        height = 0;
                        range = 0;
                        return false;
                    }

                    break;
            }

            rangeSelector = (uint)(((lowBits >> 4) & 1) | (((lowBits >> 2) & 0x3) << 1));
        }

        var highPrecision = widthA6HeightB6 ? 0u : (uint)((lowBits >> 9) & 1);
        range = GetWeightRange((int)((highPrecision << 3) | rangeSelector));
        return range > 0;
    }

    private static int DecodeEndpointModes(UInt128 bits, ulong lowBits, int partitionCount, int weightBitCount, Span<int> endpointModes, out int extraCemBits)
    {
        extraCemBits = 0;

        if (partitionCount == 1)
        {
            var mode = (int)((lowBits >> 13) & 0xF);
            endpointModes[0] = mode;
            return GetEndpointValueCount(mode);
        }

        if (((lowBits >> 23) & 0x3) == 0)
        {
            var sharedMode = (int)((lowBits >> 25) & 0xF);
            var valueCount = 0;
            for (var i = 0; i < partitionCount; i++)
            {
                endpointModes[i] = sharedMode;
                valueCount += GetEndpointValueCount(sharedMode);
            }

            return valueCount;
        }

        extraCemBits = partitionCount switch
        {
            2 => 2,
            3 => 5,
            4 => 8,
            _ => 0
        };

        var extraCemStart = 128 - extraCemBits - weightBitCount;
        var cemValue = (lowBits >> 23) & 0x3F;
        var baseMode = (int)(((cemValue & 0x3) - 1) * 4);
        cemValue >>= 2;
        var cemBits = cemValue | ((ulong)GetBits(bits, extraCemStart, extraCemBits) << 4);

        Span<int> c = stackalloc int[4];
        for (var i = 0; i < partitionCount; i++)
        {
            c[i] = (int)(cemBits & 1);
            cemBits >>= 1;
        }

        var total = 0;
        for (var i = 0; i < partitionCount; i++)
        {
            var m = (int)(cemBits & 0x3);
            cemBits >>= 2;
            var mode = baseMode + (4 * c[i]) + m;
            endpointModes[i] = mode;
            total += GetEndpointValueCount(mode);
        }

        return total;
    }

    private static bool TryFitColorRange(int colorValueCount, int maxColorBits, out int range, out int bitCount)
    {
        ReadOnlySpan<int> ranges = [255, 191, 159, 127, 95, 79, 63, 47, 39, 31, 23, 19, 15, 11, 9, 7, 5];
        foreach (var candidate in BclCompat.ReadOnlyItems(ranges))
        {
            var candidateBits = GetBiseBitCount(colorValueCount, candidate);
            if (candidateBits <= maxColorBits)
            {
                range = candidate;
                bitCount = candidateBits;
                return true;
            }
        }

        range = 0;
        bitCount = 0;
        return false;
    }

    private static int GetWeightRange(int index) => index switch
    {
        2 => 1,
        3 => 2,
        4 => 3,
        5 => 4,
        6 => 5,
        7 => 7,
        10 => 9,
        11 => 11,
        12 => 15,
        13 => 19,
        14 => 23,
        15 => 31,
        _ => -1
    };

    private static int GetEndpointValueCount(int mode) => ((mode >> 2) + 1) * 2;

    private static void DecodeBiseValues(UInt128 bits, int startBit, int bitCount, int range, int valueCount, Span<int> result)
    {
        var source = GetBits(bits, startBit, bitCount);
        DecodeBiseSequence(source, range, valueCount, result);
    }

    private static void DecodeBiseWeights(UInt128 bits, int bitCount, int range, int valueCount, Span<int> result)
    {
        var source = ReverseBits(bits) & GetMask(bitCount);
        DecodeBiseSequence(source, range, valueCount, result);
    }

    private static void DecodeBiseSequence(UInt128 source, int range, int valueCount, Span<int> result)
    {
        var packing = GetBisePacking(range);
        var bitOffset = 0;
        if (packing.Mode == BiseMode.Bits)
        {
            for (var i = 0; i < valueCount; i++)
            {
                result[i] = (int)ReadBits(source, ref bitOffset, packing.Bits);
            }

            return;
        }

        var blockValues = new IntegerSequenceBlock();
        var valuesPerBlock = packing.Mode == BiseMode.Trits ? 5 : 3;
        var blockBitCount = (valuesPerBlock * packing.Bits) + (packing.Mode == BiseMode.Trits ? 8 : 7);
        var totalBits = GetBiseBitCount(valueCount, range);
        var resultIndex = 0;

        while (bitOffset < totalBits)
        {
            var bitsToRead = Math.Min(blockBitCount, totalBits - bitOffset);
            var encodedBlock = ReadBits(source, ref bitOffset, bitsToRead);
            if (packing.Mode == BiseMode.Trits)
            {
                DecodeTritBlock(encodedBlock, packing.Bits, blockValues.AsSpan());
            }
            else
            {
                DecodeQuintBlock(encodedBlock, packing.Bits, blockValues.AsSpan());
            }

            for (var i = 0; i < valuesPerBlock && resultIndex < valueCount; i++)
            {
                result[resultIndex++] = blockValues[i];
            }
        }
    }

    private static void DecodeTritBlock(ulong encodedBlock, int bits, Span<int> values)
    {
        var bitPosition = 0;
        var mantissaMask = bits == 0 ? 0UL : (1UL << bits) - 1;
        var m0 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        bitPosition += bits;
        var packedTrits = (encodedBlock >> bitPosition) & 0x3;
        bitPosition += 2;
        var m1 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        bitPosition += bits;
        packedTrits |= ((encodedBlock >> bitPosition) & 0x3) << 2;
        bitPosition += 2;
        var m2 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        bitPosition += bits;
        packedTrits |= ((encodedBlock >> bitPosition) & 0x1) << 4;
        bitPosition++;
        var m3 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        bitPosition += bits;
        packedTrits |= ((encodedBlock >> bitPosition) & 0x3) << 5;
        bitPosition += 2;
        var m4 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        packedTrits |= ((encodedBlock >> (bitPosition + bits)) & 0x1) << 7;

        DecodePackedTrits((int)packedTrits, out var t0, out var t1, out var t2, out var t3, out var t4);
        values[0] = (t0 << bits) | m0;
        values[1] = (t1 << bits) | m1;
        values[2] = (t2 << bits) | m2;
        values[3] = (t3 << bits) | m3;
        values[4] = (t4 << bits) | m4;
    }

    private static void DecodeQuintBlock(ulong encodedBlock, int bits, Span<int> values)
    {
        var bitPosition = 0;
        var mantissaMask = bits == 0 ? 0UL : (1UL << bits) - 1;
        var m0 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        bitPosition += bits;
        var packedQuints = (encodedBlock >> bitPosition) & 0x7;
        bitPosition += 3;
        var m1 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        bitPosition += bits;
        packedQuints |= ((encodedBlock >> bitPosition) & 0x3) << 3;
        bitPosition += 2;
        var m2 = (int)((encodedBlock >> bitPosition) & mantissaMask);
        packedQuints |= ((encodedBlock >> (bitPosition + bits)) & 0x3) << 5;

        DecodePackedQuints((int)packedQuints, out var q0, out var q1, out var q2);
        values[0] = (q0 << bits) | m0;
        values[1] = (q1 << bits) | m1;
        values[2] = (q2 << bits) | m2;
    }

    private static void DecodePackedTrits(int packed, out int t0, out int t1, out int t2, out int t3, out int t4)
    {
        int c;
        if (((packed >> 2) & 0x7) == 0x7)
        {
            c = (((packed >> 5) & 0x7) << 2) | (packed & 0x3);
            t4 = 2;
            t3 = 2;
        }
        else
        {
            c = packed & 0x1F;
            if (((packed >> 5) & 0x3) == 0x3)
            {
                t4 = 2;
                t3 = (packed >> 7) & 1;
            }
            else
            {
                t4 = (packed >> 7) & 1;
                t3 = (packed >> 5) & 0x3;
            }
        }

        if ((c & 0x3) == 0x3)
        {
            t2 = 2;
            t1 = (c >> 4) & 1;
            var c3 = (c >> 3) & 1;
            var c2 = (c >> 2) & 1;
            t0 = (c3 << 1) | (c2 & (c3 ^ 1));
        }
        else if (((c >> 2) & 0x3) == 0x3)
        {
            t2 = 2;
            t1 = 2;
            t0 = c & 0x3;
        }
        else
        {
            t2 = (c >> 4) & 1;
            t1 = (c >> 2) & 0x3;
            var c1 = (c >> 1) & 1;
            var c0 = c & 1;
            t0 = (c1 << 1) | (c0 & (c1 ^ 1));
        }
    }

    private static void DecodePackedQuints(int packed, out int q0, out int q1, out int q2)
    {
        int c;
        if (((packed >> 1) & 0x3) == 0x3 && ((packed >> 5) & 0x3) == 0)
        {
            var q0Bit = packed & 1;
            q2 = (q0Bit << 2) | (((packed >> 4) & 1 & (q0Bit ^ 1)) << 1) | (((packed >> 3) & 1) & (q0Bit ^ 1));
            q1 = 4;
            q0 = 4;
            return;
        }

        if (((packed >> 1) & 0x3) == 0x3)
        {
            q2 = 4;
            c = (((packed >> 3) & 0x3) << 3) | ((((packed >> 5) & 0x3) ^ 0x3) << 1) | (packed & 1);
        }
        else
        {
            q2 = (packed >> 5) & 0x3;
            c = packed & 0x1F;
        }

        if ((c & 0x7) == 0x5)
        {
            q1 = 4;
            q0 = (c >> 3) & 0x3;
        }
        else
        {
            q1 = (c >> 3) & 0x3;
            q0 = c & 0x7;
        }
    }

    private static int UnquantizeEndpointValue(int value, int range)
    {
        var packing = GetBisePacking(range);
        var mantissa = packing.Bits == 0 ? 0 : value & ((1 << packing.Bits) - 1);
        var extra = value >> packing.Bits;

        return packing.Mode switch
        {
            BiseMode.Bits => ReplicateBits(value, packing.Bits, 8),
            BiseMode.Trits => UnquantizeEndpointTrit(extra, mantissa, range),
            BiseMode.Quints => UnquantizeEndpointQuint(extra, mantissa, range),
            _ => 0
        };
    }

    private static int UnquantizeWeight(int value, int range)
    {
        var packing = GetBisePacking(range);
        var mantissa = packing.Bits == 0 ? 0 : value & ((1 << packing.Bits) - 1);
        var extra = value >> packing.Bits;

        var unquantized = packing.Mode switch
        {
            BiseMode.Bits => ReplicateBits(value, packing.Bits, 6),
            BiseMode.Trits => UnquantizeWeightTrit(extra, mantissa, range),
            BiseMode.Quints => UnquantizeWeightQuint(extra, mantissa, range),
            _ => 0
        };

        return unquantized > 32 ? unquantized + 1 : unquantized;
    }

    private static int UnquantizeEndpointTrit(int trit, int bits, int range)
    {
        var a = (bits & 1) != 0 ? 0x1FF : 0;
        int b;
        int c;
        switch (range)
        {
            case 5:
                b = 0;
                c = 204;
                break;
            case 11:
                var x11 = (bits >> 1) & 1;
                b = (x11 << 1) | (x11 << 2) | (x11 << 4) | (x11 << 8);
                c = 93;
                break;
            case 23:
                var x23 = (bits >> 1) & 3;
                b = x23 | (x23 << 2) | (x23 << 7);
                c = 44;
                break;
            case 47:
                var x47 = (bits >> 1) & 7;
                b = x47 | (x47 << 6);
                c = 22;
                break;
            case 95:
                var x95 = (bits >> 1) & 15;
                b = (x95 >> 2) | (x95 << 5);
                c = 11;
                break;
            default:
                var x191 = (bits >> 1) & 31;
                b = (x191 >> 4) | (x191 << 4);
                c = 5;
                break;
        }

        var value = ((trit * c) + b) ^ a;
        return (a & 0x80) | (value >> 2);
    }

    private static int UnquantizeEndpointQuint(int quint, int bits, int range)
    {
        var a = (bits & 1) != 0 ? 0x1FF : 0;
        int b;
        int c;
        switch (range)
        {
            case 9:
                b = 0;
                c = 113;
                break;
            case 19:
                var x19 = (bits >> 1) & 1;
                b = (x19 << 2) | (x19 << 3) | (x19 << 8);
                c = 54;
                break;
            case 39:
                var x39 = (bits >> 1) & 3;
                b = (x39 >> 1) | (x39 << 1) | (x39 << 7);
                c = 26;
                break;
            case 79:
                var x79 = (bits >> 1) & 7;
                b = (x79 >> 1) | (x79 << 6);
                c = 13;
                break;
            default:
                var x159 = (bits >> 1) & 15;
                b = (x159 >> 3) | (x159 << 5);
                c = 6;
                break;
        }

        var value = ((quint * c) + b) ^ a;
        return (a & 0x80) | (value >> 2);
    }

    private static int UnquantizeWeightTrit(int trit, int bits, int range)
    {
        if (range == 2)
        {
            return trit switch
            {
                0 => 0,
                1 => 32,
                _ => 63
            };
        }

        var a = (bits & 1) != 0 ? 0x7F : 0;
        int b;
        int c;
        switch (range)
        {
            case 5:
                b = 0;
                c = 50;
                break;
            case 11:
                var x11 = (bits >> 1) & 1;
                b = x11 | (x11 << 2) | (x11 << 6);
                c = 23;
                break;
            default:
                var x23 = (bits >> 1) & 3;
                b = x23 | (x23 << 5);
                c = 11;
                break;
        }

        var value = ((trit * c) + b) ^ a;
        return (a & 0x20) | (value >> 2);
    }

    private static int UnquantizeWeightQuint(int quint, int bits, int range)
    {
        if (range == 4)
        {
            return quint switch
            {
                0 => 0,
                1 => 16,
                2 => 32,
                3 => 47,
                _ => 63
            };
        }

        var a = (bits & 1) != 0 ? 0x7F : 0;
        int b;
        int c;
        switch (range)
        {
            case 9:
                b = 0;
                c = 28;
                break;
            default:
                var x19 = (bits >> 1) & 1;
                b = (x19 << 1) | (x19 << 6);
                c = 13;
                break;
        }

        var value = ((quint * c) + b) ^ a;
        return (a & 0x20) | (value >> 2);
    }

    private static int ReplicateBits(int value, int sourceBits, int targetBits)
    {
        if (sourceBits == 0)
        {
            return 0;
        }

        var result = value;
        var resultBits = sourceBits;
        while (resultBits < targetBits)
        {
            var bitsToAdd = Math.Min(sourceBits, targetBits - resultBits);
            result = (result << bitsToAdd) | (value >> (sourceBits - bitsToAdd));
            resultBits += bitsToAdd;
        }

        return result;
    }

    private static BisePacking GetBisePacking(int range)
    {
        var values = range + 1;
        if (IsPowerOfTwo(values))
        {
            return new BisePacking(BiseMode.Bits, Log2(values));
        }

        if (values % 3 == 0 && IsPowerOfTwo(values / 3))
        {
            return new BisePacking(BiseMode.Trits, Log2(values / 3));
        }

        return new BisePacking(BiseMode.Quints, Log2(values / 5));
    }

    private static int GetBiseBitCount(int valueCount, int range)
    {
        var packing = GetBisePacking(range);
        return packing.Mode switch
        {
            BiseMode.Trits => (valueCount * packing.Bits) + (((valueCount * 8) + 4) / 5),
            BiseMode.Quints => (valueCount * packing.Bits) + (((valueCount * 7) + 2) / 3),
            _ => valueCount * packing.Bits
        };
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

    private static int Log2(int value)
    {
        var result = 0;
        while (value > 1)
        {
            result++;
            value >>= 1;
        }

        return result;
    }

    private static ushort LnsToFloat16Bits(int lns)
    {
        var exponent = (lns >> 11) & 0x1F;
        var mantissa = lns & 0x7FF;
        var adjustedMantissa = mantissa switch
        {
            < 512 => 3 * mantissa,
            < 1536 => (4 * mantissa) - 512,
            _ => (5 * mantissa) - 2048
        };

        var half = (exponent << 10) | (adjustedMantissa >> 3);
        return (ushort)Math.Min(half, 0x7BFF);
    }

    private static int GetPartitionIndex(int partitionCount, int partitionSeed, int x, int y, int blockWidth, int blockHeight)
    {
        if (partitionCount <= 1)
        {
            return 0;
        }

        if (blockWidth * blockHeight < 32)
        {
            x <<= 1;
            y <<= 1;
        }

        var random = ScramblePartitionSeed(partitionSeed, partitionCount);
        var seed = new PartitionSeeds();
        seed[0] = random & 0xF;
        seed[1] = (random >> 4) & 0xF;
        seed[2] = (random >> 8) & 0xF;
        seed[3] = (random >> 12) & 0xF;
        seed[4] = (random >> 16) & 0xF;
        seed[5] = (random >> 20) & 0xF;
        seed[6] = (random >> 24) & 0xF;
        seed[7] = (random >> 28) & 0xF;

        for (var i = 0; i < 8; i++)
        {
            seed[i] *= seed[i];
        }

        int shift1;
        int shift2;
        if ((partitionSeed & 1) != 0)
        {
            shift1 = (partitionSeed & 2) != 0 ? 4 : 5;
            shift2 = partitionCount == 3 ? 6 : 5;
        }
        else
        {
            shift1 = partitionCount == 3 ? 6 : 5;
            shift2 = (partitionSeed & 2) != 0 ? 4 : 5;
        }

        seed[0] >>= shift1;
        seed[1] >>= shift2;
        seed[2] >>= shift1;
        seed[3] >>= shift2;
        seed[4] >>= shift1;
        seed[5] >>= shift2;
        seed[6] >>= shift1;
        seed[7] >>= shift2;

        var a = (int)((seed[0] * (uint)x) + (seed[1] * (uint)y) + (random >> 14)) & 0x3F;
        var b = (int)((seed[2] * (uint)x) + (seed[3] * (uint)y) + (random >> 10)) & 0x3F;
        var c = (int)((seed[4] * (uint)x) + (seed[5] * (uint)y) + (random >> 6)) & 0x3F;
        var d = (int)((seed[6] * (uint)x) + (seed[7] * (uint)y) + (random >> 2)) & 0x3F;

        if (partitionCount <= 3)
        {
            d = 0;
        }

        if (partitionCount <= 2)
        {
            c = 0;
        }

        if (a >= b && a >= c && a >= d)
        {
            return 0;
        }

        return b >= c && b >= d ? 1 : c >= d ? 2 : 3;
    }

    private static uint ScramblePartitionSeed(int partitionSeed, int partitionCount)
    {
        var random = (uint)(partitionSeed + ((partitionCount - 1) * 1024));
        random ^= random >> 15;
        random -= random << 17;
        random += random << 7;
        random += random << 4;
        random ^= random >> 5;
        random += random << 16;
        random ^= random >> 7;
        random ^= random >> 3;
        random ^= random << 6;
        random ^= random >> 17;
        return random;
    }

    private static Rgba8 ReadVoidExtentUNorm(ReadOnlySpan<byte> source)
    {
        var red = (byte)(BinaryPrimitives.ReadUInt16LittleEndian(source[8..]) >> 8);
        var green = (byte)(BinaryPrimitives.ReadUInt16LittleEndian(source[10..]) >> 8);
        var blue = (byte)(BinaryPrimitives.ReadUInt16LittleEndian(source[12..]) >> 8);
        var alpha = (byte)(BinaryPrimitives.ReadUInt16LittleEndian(source[14..]) >> 8);

        return new Rgba8(red, green, blue, alpha);
    }

    private static Rgba8 ReadHdrVoidExtent(ReadOnlySpan<byte> source, bool floatingPoint) => new(
        QuantizeHalf(BinaryPrimitives.ReadUInt16LittleEndian(source[8..]), floatingPoint),
        QuantizeHalf(BinaryPrimitives.ReadUInt16LittleEndian(source[10..]), floatingPoint),
        QuantizeHalf(BinaryPrimitives.ReadUInt16LittleEndian(source[12..]), floatingPoint),
        QuantizeHalf(BinaryPrimitives.ReadUInt16LittleEndian(source[14..]), floatingPoint));

    private static UInt128 GetBits(UInt128 value, int start, int count) =>
        count <= 0 ? UInt128.Zero : (value >> start) & GetMask(count);

    private static UInt128 GetMask(int bitCount) =>
        bitCount >= 128 ? UInt128.MaxValue : ((UInt128.One << bitCount) - 1);

    private static ulong ReadBits(UInt128 value, ref int offset, int count)
    {
        var bits = (ulong)GetBits(value, offset, count);
        offset += count;
        return bits;
    }

    private static UInt128 ReverseBits(UInt128 value)
    {
        var low = (ulong)value;
        var high = (ulong)(value >> 64);
        return ((UInt128)ReverseBits64(low) << 64) | ReverseBits64(high);
    }

    private static ulong ReverseBits64(ulong value)
    {
        value = ((value & 0x5555555555555555UL) << 1) | ((value >> 1) & 0x5555555555555555UL);
        value = ((value & 0x3333333333333333UL) << 2) | ((value >> 2) & 0x3333333333333333UL);
        value = ((value & 0x0F0F0F0F0F0F0F0FUL) << 4) | ((value >> 4) & 0x0F0F0F0F0F0F0F0FUL);
        value = ((value & 0x00FF00FF00FF00FFUL) << 8) | ((value >> 8) & 0x00FF00FF00FF00FFUL);
        value = ((value & 0x0000FFFF0000FFFFUL) << 16) | ((value >> 16) & 0x0000FFFF0000FFFFUL);
        return (value << 32) | (value >> 32);
    }

    private enum BiseMode
    {
        Bits,
        Trits,
        Quints
    }

    private readonly record struct BisePacking(BiseMode Mode, int Bits);

    private struct AstcBlockInfo
    {
        public bool IsVoidExtent;
        public bool VoidExtentIsHdr;
        public int WeightWidth;
        public int WeightHeight;
        public int WeightRange;
        public int WeightBitCount;
        public int PartitionCount;
        public int PartitionIndex;
        public bool DualPlane;
        public int DualPlaneChannel;
        public int ColorStartBit;
        public int ColorBitCount;
        public int ColorRange;
        public int ColorValueCount;
        public int EndpointMode0;
        public int EndpointMode1;
        public int EndpointMode2;
        public int EndpointMode3;

        public readonly int GetEndpointMode(int index) => index switch
        {
            0 => EndpointMode0,
            1 => EndpointMode1,
            2 => EndpointMode2,
            _ => EndpointMode3
        };
    }

    private struct AstcEndpointPair
    {
        public int R0;
        public int G0;
        public int B0;
        public int A0;
        public int R1;
        public int G1;
        public int B1;
        public int A1;
        public bool RgbHdr;
        public bool AlphaHdr;
    }

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IntWeightBlock
    {
        private int element0, element1, element2, element3, element4, element5, element6, element7;
        private int element8, element9, element10, element11, element12, element13, element14, element15;
        private int element16, element17, element18, element19, element20, element21, element22, element23;
        private int element24, element25, element26, element27, element28, element29, element30, element31;
        private int element32, element33, element34, element35, element36, element37, element38, element39;
        private int element40, element41, element42, element43, element44, element45, element46, element47;
        private int element48, element49, element50, element51, element52, element53, element54, element55;
        private int element56, element57, element58, element59, element60, element61, element62, element63;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, MaxWeightValues);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), MaxWeightValues);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(MaxWeightValues)]
    private struct IntWeightBlock
    {
        private int _element0;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<int> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<int> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IntTexelBlock
    {
        private int element0, element1, element2, element3, element4, element5, element6, element7;
        private int element8, element9, element10, element11, element12, element13, element14, element15;
        private int element16, element17, element18, element19, element20, element21, element22, element23;
        private int element24, element25, element26, element27, element28, element29, element30, element31;
        private int element32, element33, element34, element35, element36, element37, element38, element39;
        private int element40, element41, element42, element43, element44, element45, element46, element47;
        private int element48, element49, element50, element51, element52, element53, element54, element55;
        private int element56, element57, element58, element59, element60, element61, element62, element63;
        private int element64, element65, element66, element67, element68, element69, element70, element71;
        private int element72, element73, element74, element75, element76, element77, element78, element79;
        private int element80, element81, element82, element83, element84, element85, element86, element87;
        private int element88, element89, element90, element91, element92, element93, element94, element95;
        private int element96, element97, element98, element99, element100, element101, element102, element103;
        private int element104, element105, element106, element107, element108, element109, element110, element111;
        private int element112, element113, element114, element115, element116, element117, element118, element119;
        private int element120, element121, element122, element123, element124, element125, element126, element127;
        private int element128, element129, element130, element131, element132, element133, element134, element135;
        private int element136, element137, element138, element139, element140, element141, element142, element143;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, MaxTexelsPerBlock);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), MaxTexelsPerBlock);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(MaxTexelsPerBlock)]
    private struct IntTexelBlock
    {
        private int _element0;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<int> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<int> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PartitionEndpoints
    {
        private AstcEndpointPair element0, element1, element2, element3;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<AstcEndpointPair> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 4);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<AstcEndpointPair> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 4);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref AstcEndpointPair this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<AstcEndpointPair> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(4)]
    private struct PartitionEndpoints
    {
        private AstcEndpointPair first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<AstcEndpointPair> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<AstcEndpointPair> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PartitionModes
    {
        private int element0, element1, element2, element3;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 4);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 4);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(4)]
    private struct PartitionModes
    {
        private int first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<int> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<int> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IntegerSequenceBlock
    {
        private int element0, element1, element2, element3, element4;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 5);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 5);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(5)]
    private struct IntegerSequenceBlock
    {
        private int first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<int> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<int> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PartitionSeeds
    {
        private uint element0, element1, element2, element3, element4, element5, element6, element7;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<uint> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 8);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<uint> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 8);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref uint this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<uint> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(8)]
    private struct PartitionSeeds
    {
        private uint first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<uint> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<uint> AsReadOnlySpan() => this;
    }
#endif
}
