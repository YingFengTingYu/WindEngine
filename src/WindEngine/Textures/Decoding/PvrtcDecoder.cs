// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class PvrtcDecoder
{
    private const int WordHeight = 4;
    private const int ModulationGridWidth = 16;
    private const int ModulationGridHeight = 8;

    private static readonly int[] SRepVals0 = [0, 3, 5, 8];

    // A PVRTC neighborhood straddles four words, including wraparound on the outer edges.
    // Reuse the right pair as the next left pair, without expanding the source to a word array.
    internal static void Decode(ReadOnlySpan<byte> source, int width, int height,
        TextureFormatInfo format, Span<Rgba8> destination)
    {
        bool versionII = format.Encoding == BlockEncoding.Pvrtc2;
        bool alpha = format.Encoding != BlockEncoding.Pvrtc1Rgb;
        byte bitsPerPixel = format.BlockWidth == 8 ? (byte)2 : (byte)4;
        int columns = format.Columns(width), rows = format.Rows(height);
        for (int y = 0; y < rows; y++)
        {
            int top = y == 0 ? rows - 1 : y - 1;
            int left = columns - 1;
            var p = ReadWord(source, GetStorageIndex(columns, rows, left, top, versionII));
            var r = ReadWord(source, GetStorageIndex(columns, rows, left, y, versionII));
            for (int x = 0; x < columns; x++)
            {
                var q = ReadWord(source, GetStorageIndex(columns, rows, x, top, versionII));
                var s = ReadWord(source, GetStorageIndex(columns, rows, x, y, versionII));
                var indices = new WordIndices(new(left, top), new(x, top), new(left, y), new(x, y));
                var pixels = DecompressWord(p, q, r, s, bitsPerPixel, versionII);
                MapDecompressedData(destination, width, height, ref pixels, indices, bitsPerPixel, alpha);
                left = x;
                p = q;
                r = s;
            }
        }
    }

    private static PvrtcWord ReadWord(ReadOnlySpan<byte> source, int wordIndex)
    {
        var offset = wordIndex * 8;
        return new PvrtcWord(
            BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(offset, 4)),
            BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(offset + 4, 4)));
    }

    private static ColorBlock DecompressWord(
        PvrtcWord p,
        PvrtcWord q,
        PvrtcWord r,
        PvrtcWord s,
        byte bitsPerPixel,
        bool versionII)
    {
        var wordWidth = GetWordWidth(bitsPerPixel);
        var halfWordWidth = wordWidth >> 1;
        const int halfWordHeight = WordHeight >> 1;
        var values = new IntGrid();
        var modes = new IntGrid();
        var upscaledColorA = new InterpolatedBlock();
        var upscaledColorB = new InterpolatedBlock();
        var pixels = new ColorBlock();

        UnpackModulations(p, 0, 0, ref values, ref modes, bitsPerPixel);
        UnpackModulations(q, wordWidth, 0, ref values, ref modes, bitsPerPixel);
        UnpackModulations(r, 0, WordHeight, ref values, ref modes, bitsPerPixel);
        UnpackModulations(s, wordWidth, WordHeight, ref values, ref modes, bitsPerPixel);

        var pa = GetColorA(p.ColorData, versionII);
        var pb = GetColorB(p.ColorData, versionII);
        var qa = GetColorA(q.ColorData, versionII);
        var qb = GetColorB(q.ColorData, versionII);
        var ra = GetColorA(r.ColorData, versionII);
        var rb = GetColorB(r.ColorData, versionII);
        var sa = GetColorA(s.ColorData, versionII);
        var sb = GetColorB(s.ColorData, versionII);

        if (versionII && (p.ColorData & 0x8000) != 0)
        {
            var pa8 = Color5554To8888(pa);
            var pb8 = Color5554To8888(pb);
            var qa8 = Color5554To8888(qa);
            var qb8 = Color5554To8888(qb);
            var ra8 = Color5554To8888(ra);
            var rb8 = Color5554To8888(rb);
            var sa8 = Color5554To8888(sa);
            var sb8 = Color5554To8888(sb);

            for (var y = 0; y < WordHeight; y++)
            {
                for (var x = 0; x < wordWidth; x++)
                {
                    var mod = GetModulationValue(ref values, ref modes, x + halfWordWidth, y + halfWordHeight, bitsPerPixel);
                    Pixel128 result;
                    if (bitsPerPixel != 2 && GetGrid(ref modes, x + halfWordWidth, y + halfWordHeight) == 1)
                    {
                        result = GetLocalPaletteColor(pa8, pb8, qa8, qb8, ra8, rb8, sa8, sb8, y, x, mod);
                    }
                    else
                    {
                        var localX = x;
                        var localY = y;
                        if (bitsPerPixel != 2)
                        {
                            localX = y;
                            localY = x;
                        }

                        var (a, b) = SelectHardTransitionEndpoints(
                            localX,
                            localY,
                            halfWordWidth,
                            halfWordHeight,
                            pa8,
                            pb8,
                            qa8,
                            qb8,
                            ra8,
                            rb8,
                            sa8,
                            sb8);
                        result = InterpolatePixel(a, b, mod);
                    }

                    pixels[WordPixelIndex(x, y, bitsPerPixel)] = result.ToColor();
                }
            }

            return pixels;
        }

        InterpolateColors(pa, qa, ra, sa, ref upscaledColorA, bitsPerPixel);
        InterpolateColors(pb, qb, rb, sb, ref upscaledColorB, bitsPerPixel);
        for (var y = 0; y < WordHeight; y++)
        {
            for (var x = 0; x < wordWidth; x++)
            {
                var mod = GetModulationValue(ref values, ref modes, x + halfWordWidth, y + halfWordHeight, bitsPerPixel);
                Pixel128 result;
                var index = y * wordWidth + x;
                if (mod > 10)
                {
                    // PVRTC-I punch-through replaces alpha but keeps interpolated RGB.
                    // PVRTC-II soft transitions use transparent black for this selector.
                    result = versionII ? default : InterpolatePixel(upscaledColorA[index], upscaledColorB[index], mod - 10) with { Alpha = 0 };
                }
                else
                {
                    result = InterpolatePixel(upscaledColorA[index], upscaledColorB[index], mod);
                }

                pixels[WordPixelIndex(x, y, bitsPerPixel)] = result.ToColor();
            }
        }

        return pixels;
    }

    private static (Pixel128 A, Pixel128 B) SelectHardTransitionEndpoints(
        int x,
        int y,
        int halfWordWidth,
        int halfWordHeight,
        Pixel128 pa,
        Pixel128 pb,
        Pixel128 qa,
        Pixel128 qb,
        Pixel128 ra,
        Pixel128 rb,
        Pixel128 sa,
        Pixel128 sb)
    {
        if (x < halfWordWidth)
        {
            return y < halfWordHeight ? (pa, pb) : (ra, rb);
        }

        return y < halfWordHeight ? (qa, qb) : (sa, sb);
    }

    private static Pixel128 GetLocalPaletteColor(
        Pixel128 pa,
        Pixel128 pb,
        Pixel128 qa,
        Pixel128 qb,
        Pixel128 ra,
        Pixel128 rb,
        Pixel128 sa,
        Pixel128 sb,
        int x,
        int y,
        int modulation)
    {
        var paletteIndex = modulation switch
        {
            0 => 0,
            3 or 4 => 1,
            5 or > 10 => 2,
            8 => 3,
            _ => -1
        };

        if (paletteIndex < 0)
        {
            return default;
        }

        return GetLocalPaletteEndpoint(pa, pb, qa, qb, ra, rb, sa, sb, x, y, paletteIndex);
    }

    private static Pixel128 GetLocalPaletteEndpoint(
        Pixel128 pa,
        Pixel128 pb,
        Pixel128 qa,
        Pixel128 qb,
        Pixel128 ra,
        Pixel128 rb,
        Pixel128 sa,
        Pixel128 sb,
        int x,
        int y,
        int paletteIndex)
    {
        if (y == 0)
        {
            if (x == 0)
            {
                return paletteIndex switch
                {
                    0 => pa,
                    1 => InterpolatePixel(pa, pb, 3),
                    2 => InterpolatePixel(pa, pb, 5),
                    _ => pb
                };
            }

            return paletteIndex switch
            {
                0 => pa,
                1 => pb,
                2 => qa,
                _ => qb
            };
        }

        if (y == 1)
        {
            if (x == 0)
            {
                return paletteIndex switch
                {
                    0 => pa,
                    1 => pb,
                    2 => ra,
                    _ => rb
                };
            }

            if (x == 1)
            {
                return paletteIndex switch
                {
                    0 => pa,
                    1 => pb,
                    2 => qa,
                    _ => rb
                };
            }

            if (x == 2)
            {
                return paletteIndex switch
                {
                    0 => pa,
                    1 => pb,
                    2 => qa,
                    _ => qb
                };
            }

            return paletteIndex switch
            {
                0 => sa,
                1 => pb,
                2 => qa,
                _ => qb
            };
        }

        if (y == 2)
        {
            if (x <= 1)
            {
                return paletteIndex switch
                {
                    0 => pa,
                    1 => pb,
                    2 => ra,
                    _ => rb
                };
            }

            if (x == 2)
            {
                return paletteIndex switch
                {
                    0 => pa,
                    1 => sb,
                    2 => ra,
                    _ => qb
                };
            }

            return paletteIndex switch
            {
                0 => sa,
                1 => sb,
                2 => qa,
                _ => qb
            };
        }

        if (x == 0)
        {
            return paletteIndex switch
            {
                0 => pa,
                1 => pb,
                2 => ra,
                _ => rb
            };
        }

        if (x == 1)
        {
            return paletteIndex switch
            {
                0 => pa,
                1 => sb,
                2 => ra,
                _ => rb
            };
        }

        if (x == 2)
        {
            return paletteIndex switch
            {
                0 => sa,
                1 => sb,
                2 => ra,
                _ => rb
            };
        }

        return paletteIndex switch
        {
            0 => sa,
            1 => sb,
            2 => ra,
            _ => qb
        };
    }

    private static Pixel128 InterpolatePixel(Pixel128 a, Pixel128 b, int modulation) => new(
        (a.Red * (8 - modulation) + b.Red * modulation) / 8,
        (a.Green * (8 - modulation) + b.Green * modulation) / 8,
        (a.Blue * (8 - modulation) + b.Blue * modulation) / 8,
        (a.Alpha * (8 - modulation) + b.Alpha * modulation) / 8);

    private static int WordPixelIndex(int x, int y, byte bitsPerPixel)
    {
        var wordWidth = GetWordWidth(bitsPerPixel);
        return bitsPerPixel == 2 ? (y * wordWidth) + x : y + (x * WordHeight);
    }

    private static Rgba8 GetColorA(uint colorData, bool versionII)
    {
        var mask = versionII ? 0x80000000u : 0x8000u;
        if ((colorData & mask) != 0)
        {
            return new Rgba8(
                (byte)((colorData & 0x7c00) >> 10),
                (byte)((colorData & 0x3e0) >> 5),
                (byte)((colorData & 0x1e) | ((colorData & 0x1e) >> 4)),
                0xf);
        }

        return new Rgba8(
            (byte)(((colorData & 0xf00) >> 7) | ((colorData & 0xf00) >> 11)),
            (byte)(((colorData & 0xf0) >> 3) | ((colorData & 0xf0) >> 7)),
            (byte)(((colorData & 0xe) << 1) | ((colorData & 0xe) >> 2)),
            (byte)((colorData & 0x7000) >> 11));
    }

    private static Rgba8 GetColorB(uint colorData, bool versionII)
    {
        if ((colorData & 0x80000000) != 0)
        {
            return new Rgba8(
                (byte)((colorData & 0x7c000000) >> 26),
                (byte)((colorData & 0x3e00000) >> 21),
                (byte)((colorData & 0x1f0000) >> 16),
                0xf);
        }

        var adds = versionII ? 1u : 0u;
        return new Rgba8(
            (byte)(((colorData & 0xf000000) >> 23) | ((colorData & 0xf000000) >> 27)),
            (byte)(((colorData & 0xf00000) >> 19) | ((colorData & 0xf00000) >> 23)),
            (byte)(((colorData & 0xf0000) >> 15) | ((colorData & 0xf0000) >> 19)),
            (byte)(((colorData & 0x70000000) >> 27) | adds));
    }

    private static Pixel128 Color5554To8888(Rgba8 color) => new(
        (color.Red << 3) | (color.Red >> 2),
        (color.Green << 3) | (color.Green >> 2),
        (color.Blue << 3) | (color.Blue >> 2),
        (color.Alpha << 4) | color.Alpha);

    private static void InterpolateColors(Rgba8 p, Rgba8 q, Rgba8 r, Rgba8 s, ref InterpolatedBlock pixels, byte bitsPerPixel)
    {
        var wordWidth = GetWordWidth(bitsPerPixel);
        var hp = new Pixel128(p.Red, p.Green, p.Blue, p.Alpha);
        var hq = new Pixel128(q.Red, q.Green, q.Blue, q.Alpha);
        var hr = new Pixel128(r.Red, r.Green, r.Blue, r.Alpha);
        var hs = new Pixel128(s.Red, s.Green, s.Blue, s.Alpha);
        var qMinusP = hq - hp;
        var sMinusR = hs - hr;

        hp *= wordWidth;
        hr *= wordWidth;

        if (bitsPerPixel == 2)
        {
            for (var x = 0; x < wordWidth; x++)
            {
                var result = hp * 4;
                var dy = hr - hp;
                for (var y = 0; y < WordHeight; y++)
                {
                    pixels[(y * wordWidth) + x] = new Pixel128(
                        (result.Red >> 7) + (result.Red >> 2),
                        (result.Green >> 7) + (result.Green >> 2),
                        (result.Blue >> 7) + (result.Blue >> 2),
                        (result.Alpha >> 5) + (result.Alpha >> 1));
                    result += dy;
                }

                hp += qMinusP;
                hr += sMinusR;
            }
        }
        else
        {
            for (var y = 0; y < WordHeight; y++)
            {
                var result = hp * 4;
                var dy = hr - hp;
                for (var x = 0; x < wordWidth; x++)
                {
                    pixels[(y * wordWidth) + x] = new Pixel128(
                        (result.Red >> 6) + (result.Red >> 1),
                        (result.Green >> 6) + (result.Green >> 1),
                        (result.Blue >> 6) + (result.Blue >> 1),
                        (result.Alpha >> 4) + result.Alpha);
                    result += dy;
                }

                hp += qMinusP;
                hr += sMinusR;
            }
        }
    }

    private static void UnpackModulations(
        PvrtcWord word,
        int offsetX,
        int offsetY,
        ref IntGrid values,
        ref IntGrid modes,
        byte bitsPerPixel)
    {
        var wordModMode = word.ColorData & 1;
        var modulationBits = word.ModulationData;
        if (bitsPerPixel == 2)
        {
            if (wordModMode != 0)
            {
                if ((modulationBits & 1) != 0)
                {
                    wordModMode = (modulationBits & (1u << 20)) != 0 ? 3u : 2u;
                    modulationBits = (modulationBits & (1u << 21)) != 0
                        ? modulationBits | (1u << 20)
                        : modulationBits & ~(1u << 20);
                }

                modulationBits = (modulationBits & 2) != 0
                    ? modulationBits | 1u
                    : modulationBits & ~1u;

                for (var y = 0; y < 4; y++)
                {
                    for (var x = 0; x < 8; x++)
                    {
                        SetGrid(ref modes, x + offsetX, y + offsetY, (int)wordModMode);
                        if (((x ^ y) & 1) == 0)
                        {
                            SetGrid(ref values, x + offsetX, y + offsetY, (int)(modulationBits & 3));
                            modulationBits >>= 2;
                        }
                    }
                }
            }
            else
            {
                for (var y = 0; y < 4; y++)
                {
                    for (var x = 0; x < 8; x++)
                    {
                        SetGrid(ref modes, x + offsetX, y + offsetY, 0);
                        SetGrid(ref values, x + offsetX, y + offsetY, (modulationBits & 1) != 0 ? 3 : 0);
                        modulationBits >>= 1;
                    }
                }
            }

            return;
        }

        if (wordModMode != 0)
        {
            for (var y = 0; y < 4; y++)
            {
                for (var x = 0; x < 4; x++)
                {
                    var value = (int)(modulationBits & 3);
                    value = value switch
                    {
                        1 => 4,
                        2 => 14,
                        3 => 8,
                        _ => value
                    };

                    SetGrid(ref modes, y + offsetY, x + offsetX, (int)wordModMode);
                    SetGrid(ref values, y + offsetY, x + offsetX, value);
                    modulationBits >>= 2;
                }
            }
        }
        else
        {
            for (var y = 0; y < 4; y++)
            {
                for (var x = 0; x < 4; x++)
                {
                    var value = (int)(modulationBits & 3) * 3;
                    if (value > 3)
                    {
                        value--;
                    }

                    SetGrid(ref modes, y + offsetY, x + offsetX, 0);
                    SetGrid(ref values, y + offsetY, x + offsetX, value);
                    modulationBits >>= 2;
                }
            }
        }
    }

    private static int GetModulationValue(ref IntGrid values, ref IntGrid modes, int x, int y, byte bitsPerPixel)
    {
        if (bitsPerPixel != 2)
        {
            return GetGrid(ref values, x, y);
        }

        var mode = GetGrid(ref modes, x, y);
        if (mode == 0 || ((x ^ y) & 1) == 0)
        {
            return SRepVals0[GetGrid(ref values, x, y)];
        }

        if (mode == 1)
        {
            return (
                SRepVals0[GetGrid(ref values, x, y - 1)] +
                SRepVals0[GetGrid(ref values, x, y + 1)] +
                SRepVals0[GetGrid(ref values, x - 1, y)] +
                SRepVals0[GetGrid(ref values, x + 1, y)] +
                2) >> 2;
        }

        if (mode == 2)
        {
            return (SRepVals0[GetGrid(ref values, x - 1, y)] + SRepVals0[GetGrid(ref values, x + 1, y)] + 1) >> 1;
        }

        return (SRepVals0[GetGrid(ref values, x, y - 1)] + SRepVals0[GetGrid(ref values, x, y + 1)] + 1) >> 1;
    }

    private static void MapDecompressedData(
        Span<Rgba8> output,
        int outputWidth,
        int outputHeight,
        ref ColorBlock word,
        WordIndices words,
        byte bitsPerPixel,
        bool hasAlpha)
    {
        var wordWidth = GetWordWidth(bitsPerPixel);
        var dw = wordWidth >> 1;
        const int dh = WordHeight >> 1;

        for (var y = 0; y < dh; y++)
        {
            for (var x = 0; x < dw; x++)
            {
                WriteOutput(
                    output,
                    outputWidth,
                    outputHeight,
                    ((words.P.Y * WordHeight) + y + dh, (words.P.X * wordWidth) + x + dw),
                    word[(y * wordWidth) + x],
                    hasAlpha);
                WriteOutput(
                    output,
                    outputWidth,
                    outputHeight,
                    ((words.Q.Y * WordHeight) + y + dh, (words.Q.X * wordWidth) + x),
                    word[(y * wordWidth) + x + dw],
                    hasAlpha);
                WriteOutput(
                    output,
                    outputWidth,
                    outputHeight,
                    ((words.R.Y * WordHeight) + y, (words.R.X * wordWidth) + x + dw),
                    word[((y + dh) * wordWidth) + x],
                    hasAlpha);
                WriteOutput(
                    output,
                    outputWidth,
                    outputHeight,
                    ((words.S.Y * WordHeight) + y, (words.S.X * wordWidth) + x),
                    word[((y + dh) * wordWidth) + x + dw],
                    hasAlpha);
            }
        }
    }

    private static void WriteOutput(
        Span<Rgba8> output,
        int width,
        int height,
        (int Y, int X) position,
        Rgba8 color,
        bool hasAlpha)
    {
        if ((uint)position.X >= (uint)width || (uint)position.Y >= (uint)height)
        {
            return;
        }

        output[(position.Y * width) + position.X] = new Rgba8(
            color.Red,
            color.Green,
            color.Blue,
            hasAlpha ? color.Alpha : byte.MaxValue);
    }

    private static int GetStorageIndex(int xSize, int ySize, int xPos, int yPos, bool versionII)
    {
        if (versionII)
        {
            return (yPos * xSize) + xPos;
        }

        var minDimension = xSize;
        var maxValue = yPos;
        var twiddled = 0;
        var sourceBitPosition = 1;
        var destinationBitPosition = 1;
        var shiftCount = 0;
        if (ySize < xSize)
        {
            minDimension = ySize;
            maxValue = xPos;
        }

        while (sourceBitPosition < minDimension)
        {
            if ((yPos & sourceBitPosition) != 0)
            {
                twiddled |= destinationBitPosition;
            }

            if ((xPos & sourceBitPosition) != 0)
            {
                twiddled |= destinationBitPosition << 1;
            }

            sourceBitPosition <<= 1;
            destinationBitPosition <<= 2;
            shiftCount++;
        }

        maxValue >>= shiftCount;
        twiddled |= maxValue << (shiftCount << 1);
        return twiddled;
    }

    private static int GetWordWidth(byte bitsPerPixel) => bitsPerPixel == 2 ? 8 : 4;

    private static int GridIndex(int x, int y) => (y * ModulationGridWidth) + x;

    private static int GetGrid(ref IntGrid grid, int x, int y) => grid[GridIndex(x, y)];

    private static void SetGrid(ref IntGrid grid, int x, int y, int value) => grid[GridIndex(x, y)] = value;

    private readonly record struct PvrtcWord(uint ModulationData, uint ColorData);

    private readonly record struct WordCoordinate(int X, int Y);

    private readonly record struct WordIndices(WordCoordinate P, WordCoordinate Q, WordCoordinate R, WordCoordinate S);

    private readonly record struct Pixel128(int Red, int Green, int Blue, int Alpha)
    {
        public static Pixel128 operator +(Pixel128 left, Pixel128 right) => new(
            left.Red + right.Red,
            left.Green + right.Green,
            left.Blue + right.Blue,
            left.Alpha + right.Alpha);

        public static Pixel128 operator -(Pixel128 left, Pixel128 right) => new(
            left.Red - right.Red,
            left.Green - right.Green,
            left.Blue - right.Blue,
            left.Alpha - right.Alpha);

        public static Pixel128 operator *(Pixel128 value, int scale) => new(
            value.Red * scale,
            value.Green * scale,
            value.Blue * scale,
            value.Alpha * scale);

        public Rgba8 ToColor() => new(ClampByte(Red), ClampByte(Green), ClampByte(Blue), ClampByte(Alpha));

        private static byte ClampByte(int value)
        {
            if (value <= byte.MinValue)
            {
                return byte.MinValue;
            }

            return value >= byte.MaxValue ? byte.MaxValue : (byte)value;
        }
    }

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IntGrid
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

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, ModulationGridWidth * ModulationGridHeight);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), ModulationGridWidth * ModulationGridHeight);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(ModulationGridWidth * ModulationGridHeight)]
    private struct IntGrid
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
    private struct InterpolatedBlock
    {
        private Pixel128 element0, element1, element2, element3, element4, element5, element6, element7;
        private Pixel128 element8, element9, element10, element11, element12, element13, element14, element15;
        private Pixel128 element16, element17, element18, element19, element20, element21, element22, element23;
        private Pixel128 element24, element25, element26, element27, element28, element29, element30, element31;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Pixel128> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 32);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<Pixel128> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 32);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref Pixel128 this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Pixel128> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(32)]
    private struct InterpolatedBlock
    {
        private Pixel128 _element0;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<Pixel128> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<Pixel128> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ColorBlock
    {
        private Rgba8 element0, element1, element2, element3, element4, element5, element6, element7;
        private Rgba8 element8, element9, element10, element11, element12, element13, element14, element15;
        private Rgba8 element16, element17, element18, element19, element20, element21, element22, element23;
        private Rgba8 element24, element25, element26, element27, element28, element29, element30, element31;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Rgba8> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 32);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<Rgba8> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 32);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref Rgba8 this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Rgba8> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(32)]
    private struct ColorBlock
    {
        private Rgba8 _element0;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<Rgba8> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<Rgba8> AsReadOnlySpan() => this;
    }
#endif
}
