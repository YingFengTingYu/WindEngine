// ASTC block layouts follow Binomial's Basis Universal ETC1S transcoder,
// Copyright (C) 2019-2026 Binomial LLC. Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
// This is a modified C# implementation using the engine's endpoint/selector fitting.

using System.Buffers.Binary;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    private static void TranscodeEtc1sBc7(ReadOnlySpan<byte> color, ReadOnlySpan<byte> alpha, Span<byte> dst)
    {
        uint colorBits = BinaryPrimitives.ReadUInt32BigEndian(color[4..]);
        uint alphaBits = BinaryPrimitives.ReadUInt32BigEndian(alpha[4..]);
        Span<byte> endpoints = stackalloc byte[8];
        int rgbMap = FitFourSelectors(color, SelectorMask(colorBits), 3, FitRange.Bc7Rgb, endpoints);
        int alphaMap = FitFourSelectors(alpha, SelectorMask(alphaBits), 1, FitRange.Byte, endpoints[6..], 1);
        bool invertRgb = ((rgbMap >> (2 * ReadSelector(colorBits, 0))) & 2) != 0;
        bool invertAlpha = ((alphaMap >> (2 * ReadSelector(alphaBits, 0))) & 2) != 0;
        if (invertRgb) ReverseEndpoints(endpoints[..6]);
        if (invertAlpha) ReverseEndpoints(endpoints[6..]);

        dst.Clear();
        dst[0] = 1 << 5; // Mode 5, rotation 0, independent RGB and alpha weight planes.
        int bit = 8;
        for (int i = 0; i < 8; i++) WriteLittleBits(dst, ref bit, endpoints[i], i < 6 ? 7 : 8);
        WriteBc7Plane(dst, ref bit, colorBits, rgbMap, invertRgb);
        WriteBc7Plane(dst, ref bit, alphaBits, alphaMap, invertAlpha);
    }

    private static void WriteBc7Plane(Span<byte> dst, ref int bit, uint bits, int map, bool invert)
    {
        int xor = invert ? 3 : 0;
        for (int p = 0; p < 16; p++)
        {
            int value = (map >> (2 * ReadSelector(bits, p))) & 3;
            WriteLittleBits(dst, ref bit, value ^ xor, p == 0 ? 1 : 2);
        }
    }
}
