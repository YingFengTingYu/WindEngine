// ASTC block layouts follow Binomial's Basis Universal ETC1S transcoder,
// Copyright (C) 2019-2026 Binomial LLC. Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
// This is a modified C# implementation using the engine's endpoint/selector fitting.

using System.Buffers.Binary;
using WindEngine.Textures.Basis.Shared;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    private static void TranscodeEtc1sAstc(ReadOnlySpan<byte> color, ReadOnlySpan<byte> alpha, Span<byte> dst)
    {
        uint colorBits = BinaryPrimitives.ReadUInt32BigEndian(color[4..]);
        uint alphaBits = BinaryPrimitives.ReadUInt32BigEndian(alpha[4..]);
        int rgbMask = SelectorMask(colorBits), aMask = SelectorMask(alphaBits);
        int numRgb = System.Numerics.BitOperations.PopCount((uint)rgbMask);
        int numAlpha = System.Numerics.BitOperations.PopCount((uint)aMask);
        bool solid = numRgb == 1 && numAlpha == 1;
        bool binary = numRgb <= 2 && numAlpha <= 2;
        int constantAlpha = numAlpha != 1 ? -1 : Math.Clamp(Expand5(alpha[1] >> 3) +
            Modifier(alpha[3] >> 5, ReadSelector(alphaBits, 0)), 0, 255);
        // A single-plane RGB block omits alpha, so use it only for fully opaque blocks.
        bool dualPlane = constantAlpha != 255 || binary;
        FitRange range = !binary && dualPlane ? FitRange.Astc48 : FitRange.Byte;
        Span<byte> endpoints = stackalloc byte[8];
        int rgbMap = FitFourSelectors(color, rgbMask, 3, range, endpoints);
        int alphaMap = FitFourSelectors(alpha, aMask, 1, range, endpoints[6..], 1);
        if (solid)
        {
            AstcBlockPacker.PackEtc1sAstcSolid(dst, endpoints);
            return;
        }
        // The ASTC RGB-direct decoder interprets descending RGB endpoints as blue-contracted.
        int first = DecodeEndpoint(range, endpoints[0]) + DecodeEndpoint(range, endpoints[2]) + DecodeEndpoint(range, endpoints[4]);
        int second = DecodeEndpoint(range, endpoints[1]) + DecodeEndpoint(range, endpoints[3]) + DecodeEndpoint(range, endpoints[5]);
        if (first > second)
        {
            ReverseEndpoints(endpoints[..6]);
            rgbMap ^= 255;
        }

        Span<byte> weights = stackalloc byte[32];
        int stride = dualPlane ? 2 : 1;
        for (int p = 0; p < 16; p++)
        {
            int rgb = (rgbMap >> (2 * ReadSelector(colorBits, p))) & 3;
            weights[p * stride] = (byte)(binary ? rgb / 3 : rgb);
            if (dualPlane)
            {
                int a = (alphaMap >> (2 * ReadSelector(alphaBits, p))) & 3;
                weights[p * stride + 1] = (byte)(binary ? a / 3 : a);
            }
        }
        AstcBlockPacker.PackEtc1sAstcWeights(dst, endpoints, weights[..(stride * 16)], binary, dualPlane);
    }

    private enum FitRange { Byte, Astc48, Bc7Rgb }

    // A codebook entry contributes at most four colors, so fit all monotone
    // two-bit selector mappings over those values, never a reconstructed pixel block.
}
