// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Textures.Decoding.Colors;
using WindEngine.Textures.Decoding.Formats;
using WindEngine.Textures.Decoding.Bitmaps;

namespace WindEngine.Textures.Decoding.Codecs;

internal sealed class PvrtcTextureCoder
{
    private const int WordHeight = 4;
    private const int ModulationGridWidth = 16;
    private const int ModulationGridHeight = 8;

    private static readonly TextureFormat[] SSupportedFormats =
    [
        TextureFormats.RgbPvrtcI2BppUNorm,
        TextureFormats.RgbPvrtcI2BppSrgb,
        TextureFormats.RgbaPvrtcI2BppUNorm,
        TextureFormats.RgbaPvrtcI2BppSrgb,
        TextureFormats.RgbPvrtcI4BppUNorm,
        TextureFormats.RgbPvrtcI4BppSrgb,
        TextureFormats.RgbaPvrtcI4BppUNorm,
        TextureFormats.RgbaPvrtcI4BppSrgb,
        TextureFormats.RgbaPvrtcII2BppUNorm,
        TextureFormats.RgbaPvrtcII2BppSrgb,
        TextureFormats.RgbaPvrtcII4BppUNorm,
        TextureFormats.RgbaPvrtcII4BppSrgb,
        TextureFormats.RgbPvrtcI6BppFloat,
        TextureFormats.RgbPvrtcI8BppFloat,
        TextureFormats.RgbPvrtcII6BppFloat,
        TextureFormats.RgbPvrtcII8BppFloat
    ];

    private static readonly int[] SRepVals0 = [0, 3, 5, 8];


    public PvrtcTextureCoder(TextureFormat format)
    {
        if (!IsSupported(format))
        {
            throw CreateUnsupportedFormatException(format);
        }

        Format = format;
    }

    public TextureFormat Format { get; }

    public static bool IsSupported(TextureFormat format)
    {
        foreach (var supportedFormat in SSupportedFormats)
        {
            if (format == supportedFormat)
            {
                return true;
            }
        }

        return false;
    }

    public static int GetEncodedByteCount(TextureFormat format, int width, int height)
    {
        var info = GetFormatInfo(format);
        ValidateDimensions(info, width, height);
        return GetEncodedByteCount(info, width, height);
    }

    /// <summary>
    /// Decodes a PVRTC payload into <typeparamref name="TPixel"/> pixels. sRGB PVRTC formats are converted
    /// from sRGB storage bytes to the destination pixel type's normal color space.
    /// </summary>
    public void Decode<TPixel>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var info = GetFormatInfo(Format);
        ValidateDimensions(info, destination.Width, destination.Height);
        ValidateSourceLength(Format, destination.Width, destination.Height, source);

        if (info.IsHdr)
        {
            if (typeof(TPixel) == typeof(Rgba32Float))
            {
                DecodeLinear(
                    Format,
                    destination.Width,
                    destination.Height,
                    source,
                    MemoryMarshal.Cast<TPixel, Rgba32Float>(destination.Pixels));
                return;
            }

            var texelCount = checked(destination.Width * destination.Height);
            var linear = ArrayPool<Rgba32Float>.Shared.Rent(texelCount);
            try
            {
                var linearSpan = linear.AsSpan(0, texelCount);
                DecodeLinear(Format, destination.Width, destination.Height, source, linearSpan);
                CopyFromLinear(linearSpan, destination);
                return;
            }
            finally
            {
                ArrayPool<Rgba32Float>.Shared.Return(linear);
            }
        }

        if (typeof(TPixel) == typeof(Rgba8UNorm))
        {
            var rgbaDestination = MemoryMarshal.Cast<TPixel, Rgba8UNorm>(destination.Pixels);
            DecodeRgba8(Format, destination.Width, destination.Height, source, rgbaDestination);
            if (IsSrgb(Format))
            {
                DecodeSrgbColors(rgbaDestination);
            }

            return;
        }

        var colorCount = checked(destination.Width * destination.Height);
        var colors = ArrayPool<Rgba8UNorm>.Shared.Rent(colorCount);
        try
        {
            var colorSpan = colors.AsSpan(0, colorCount);
            DecodeToRgba8Storage(info, destination.Width, destination.Height, source, colorSpan);
            var decodeSrgb = IsSrgb(Format);
            var pixels = destination.Pixels;
            for (var i = 0; i < colorSpan.Length; i++)
            {
                pixels[i] = decodeSrgb
                    ? RgbaColorConversions.FromSrgbStorage<TPixel>(colorSpan[i])
                    : TPixel.FromRgba8UNorm(colorSpan[i]);
            }
        }
        finally
        {
            ArrayPool<Rgba8UNorm>.Shared.Return(colors);
        }
    }

    /// <summary>
    /// Decodes into RGBA8 storage bytes. For sRGB PVRTC formats, RGB remains sRGB encoded; use
    /// <see cref="Decode{TPixel}"/> or <see cref="DecodeLinear"/> when color-space conversion is desired.
    /// </summary>
    public static void DecodeRgba8(
        TextureFormat format,
        int width,
        int height,
        ReadOnlySpan<byte> source,
        Span<Rgba8UNorm> destination)
    {
        var info = GetFormatInfo(format);
        ValidateDimensions(info, width, height);
        ValidateSourceLength(format, width, height, source);
        ValidateTexelSpan(width, height, destination.Length, nameof(destination));

        if (info.IsHdr)
        {
            var texelCount = checked(width * height);
            var linear = ArrayPool<Rgba32Float>.Shared.Rent(texelCount);
            try
            {
                var linearSpan = linear.AsSpan(0, texelCount);
                DecodeLinear(format, width, height, source, linearSpan);
                for (var i = 0; i < linearSpan.Length; i++)
                {
                    destination[i] = Rgba8UNorm.FromRgba32Float(linearSpan[i]);
                }

                return;
            }
            finally
            {
                ArrayPool<Rgba32Float>.Shared.Return(linear);
            }
        }

        var colorCount = checked(width * height);
        DecodeToRgba8Storage(info, width, height, source, destination[..colorCount]);
    }

    /// <summary>
    /// Decodes into linear RGBA float pixels. sRGB PVRTC formats are converted from sRGB storage bytes.
    /// </summary>
    public static void DecodeLinear(
        TextureFormat format,
        int width,
        int height,
        ReadOnlySpan<byte> source,
        Span<Rgba32Float> destination)
    {
        var info = GetFormatInfo(format);
        ValidateDimensions(info, width, height);
        ValidateSourceLength(format, width, height, source);
        ValidateTexelSpan(width, height, destination.Length, nameof(destination));

        if (info.IsHdr)
        {
            DecodeHdr(info, width, height, source, destination);
            return;
        }

        var colorCount = checked(width * height);
        var colors = ArrayPool<Rgba8UNorm>.Shared.Rent(colorCount);
        try
        {
            var colorSpan = colors.AsSpan(0, colorCount);
            DecodeToRgba8Storage(info, width, height, source, colorSpan);
            var srgb = IsSrgb(format);
            for (var i = 0; i < colorSpan.Length; i++)
            {
                destination[i] = StorageRgba8ToLinear(colorSpan[i], srgb);
            }
        }
        finally
        {
            ArrayPool<Rgba8UNorm>.Shared.Return(colors);
        }
    }

    private static void CopyFromLinear<TPixel>(ReadOnlySpan<Rgba32Float> source, BitmapView<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var pixelIndex = 0;
        for (var y = 0; y < destination.Height; y++)
        {
            var row = destination.GetRowSpan(y);
            for (var x = 0; x < destination.Width; x++)
            {
                row[x] = TPixel.FromRgba32Float(source[pixelIndex++]);
            }
        }
    }

    private static void DecodeHdr(
        PvrtcFormatInfo info,
        int width,
        int height,
        ReadOnlySpan<byte> source,
        Span<Rgba32Float> destination)
    {
        var lumaByteCount = GetPvrtcByteCount(info, width, height, 4);
        var chromaByteCount = GetPvrtcByteCount(info, width, height, info.ChromaBitsPerPixel);
        var texelCount = checked(width * height);
        var luma = ArrayPool<Rgba8UNorm>.Shared.Rent(texelCount);
        var chroma = ArrayPool<Rgba8UNorm>.Shared.Rent(texelCount);
        try
        {
            var lumaSpan = luma.AsSpan(0, texelCount);
            var chromaSpan = chroma.AsSpan(0, texelCount);
            DecodeRgba8(GetLumaFormat(info), width, height, source[..lumaByteCount], lumaSpan);
            DecodeRgba8(
                GetChromaFormat(info),
                width,
                height,
                source.Slice(lumaByteCount, chromaByteCount),
                chromaSpan);

            for (var i = 0; i < destination.Length; i++)
            {
                var chromaRed = ByteToUnit(chromaSpan[i].Red);
                var chromaGreen = ByteToUnit(chromaSpan[i].Green);
                var chromaBlue = ByteToUnit(chromaSpan[i].Blue);
                if (chromaRed <= 0f && chromaGreen <= 0f && chromaBlue <= 0f)
                {
                    destination[i] = new Rgba32Float(0f, 0f, 0f, 1f);
                    continue;
                }

                var decodedLuma = DecodeHdrLumaBytes(lumaSpan[i]);
                destination[i] = new Rgba32Float(
                    decodedLuma * 4f * chromaRed,
                    decodedLuma * 2f * chromaGreen,
                    decodedLuma * 4f * chromaBlue,
                    1f);
            }
        }
        finally
        {
            ArrayPool<Rgba8UNorm>.Shared.Return(luma);
            ArrayPool<Rgba8UNorm>.Shared.Return(chroma);
        }
    }

    private static void DecodeToRgba8Storage(
        PvrtcFormatInfo info,
        int width,
        int height,
        ReadOnlySpan<byte> source,
        Span<Rgba8UNorm> destination)
    {
        var storageExtent = GetStorageExtent(info, width, height, info.BitsPerPixel);
        var wordCount = GetWordCount(info, storageExtent.Width, storageExtent.Height);
        var words = ArrayPool<PvrtcWord>.Shared.Rent(wordCount);

        var wordWidth = GetWordWidth(info.BitsPerPixel);
        var numXWords = storageExtent.Width / wordWidth;
        var numYWords = storageExtent.Height / WordHeight;

        try
        {
            var wordSpan = words.AsSpan(0, wordCount);
            ReadWords(info, storageExtent.Width, storageExtent.Height, source, wordSpan);

            for (var wordY = -1; wordY < numYWords - 1; wordY++)
            {
                for (var wordX = -1; wordX < numXWords - 1; wordX++)
                {
                    var indices = new WordIndices(
                        new WordCoordinate(WrapWordIndex(numXWords, wordX), WrapWordIndex(numYWords, wordY)),
                        new WordCoordinate(WrapWordIndex(numXWords, wordX + 1), WrapWordIndex(numYWords, wordY)),
                        new WordCoordinate(WrapWordIndex(numXWords, wordX), WrapWordIndex(numYWords, wordY + 1)),
                        new WordCoordinate(WrapWordIndex(numXWords, wordX + 1), WrapWordIndex(numYWords, wordY + 1)));

                    var p = wordSpan[GetStorageIndex(numXWords, numYWords, indices.P.X, indices.P.Y, info.VersionII)];
                    var q = wordSpan[GetStorageIndex(numXWords, numYWords, indices.Q.X, indices.Q.Y, info.VersionII)];
                    var r = wordSpan[GetStorageIndex(numXWords, numYWords, indices.R.X, indices.R.Y, info.VersionII)];
                    var s = wordSpan[GetStorageIndex(numXWords, numYWords, indices.S.X, indices.S.Y, info.VersionII)];

                    var pixels = DecompressWord(p, q, r, s, info.BitsPerPixel, info.VersionII);
                    MapDecompressedData(
                        destination,
                        width,
                        height,
                        ref pixels,
                        indices,
                        info.BitsPerPixel,
                        info.HasAlpha);
                }
            }
        }
        finally
        {
            ArrayPool<PvrtcWord>.Shared.Return(words);
        }
    }

    private static void ReadWords(PvrtcFormatInfo info, int width, int height, ReadOnlySpan<byte> source, Span<PvrtcWord> destination)
    {
        var wordCount = GetWordCount(info, width, height);
        for (var i = 0; i < wordCount; i++)
        {
            destination[i] = ReadWord(source, i);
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
        var upscaledColorA = new PixelBlock();
        var upscaledColorB = new PixelBlock();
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

    private static Rgba8UNorm GetColorA(uint colorData, bool versionII)
    {
        var mask = versionII ? 0x80000000u : 0x8000u;
        if ((colorData & mask) != 0)
        {
            return new Rgba8UNorm(
                (byte)((colorData & 0x7c00) >> 10),
                (byte)((colorData & 0x3e0) >> 5),
                (byte)((colorData & 0x1e) | ((colorData & 0x1e) >> 4)),
                0xf);
        }

        return new Rgba8UNorm(
            (byte)(((colorData & 0xf00) >> 7) | ((colorData & 0xf00) >> 11)),
            (byte)(((colorData & 0xf0) >> 3) | ((colorData & 0xf0) >> 7)),
            (byte)(((colorData & 0xe) << 1) | ((colorData & 0xe) >> 2)),
            (byte)((colorData & 0x7000) >> 11));
    }

    private static Rgba8UNorm GetColorB(uint colorData, bool versionII)
    {
        if ((colorData & 0x80000000) != 0)
        {
            return new Rgba8UNorm(
                (byte)((colorData & 0x7c000000) >> 26),
                (byte)((colorData & 0x3e00000) >> 21),
                (byte)((colorData & 0x1f0000) >> 16),
                0xf);
        }

        var adds = versionII ? 1u : 0u;
        return new Rgba8UNorm(
            (byte)(((colorData & 0xf000000) >> 23) | ((colorData & 0xf000000) >> 27)),
            (byte)(((colorData & 0xf00000) >> 19) | ((colorData & 0xf00000) >> 23)),
            (byte)(((colorData & 0xf0000) >> 15) | ((colorData & 0xf0000) >> 19)),
            (byte)(((colorData & 0x70000000) >> 27) | adds));
    }

    private static Pixel128 Color5554To8888(Rgba8UNorm color) => new(
        (color.Red << 3) | (color.Red >> 2),
        (color.Green << 3) | (color.Green >> 2),
        (color.Blue << 3) | (color.Blue >> 2),
        (color.Alpha << 4) | color.Alpha);

    private static void InterpolateColors(Rgba8UNorm p, Rgba8UNorm q, Rgba8UNorm r, Rgba8UNorm s, ref PixelBlock pixels, byte bitsPerPixel)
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
        Span<Rgba8UNorm> output,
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
        Span<Rgba8UNorm> output,
        int width,
        int height,
        (int Y, int X) position,
        Rgba8UNorm color,
        bool hasAlpha)
    {
        if ((uint)position.X >= (uint)width || (uint)position.Y >= (uint)height)
        {
            return;
        }

        output[(position.Y * width) + position.X] = new Rgba8UNorm(
            color.Red,
            color.Green,
            color.Blue,
            hasAlpha ? color.Alpha : byte.MaxValue);
    }

    private static float DecodeHdrLumaBytes(Rgba8UNorm value) =>
        MathF.Pow(2f, ((value.Red + value.Green) - 255f) / 16f);

    private static Rgba32Float StorageRgba8ToLinear(Rgba8UNorm rgba, bool srgb) => srgb
        ? new Rgba32Float(
            RgbaColorConversions.Srgb8ToLinearFloat(rgba.Red),
            RgbaColorConversions.Srgb8ToLinearFloat(rgba.Green),
            RgbaColorConversions.Srgb8ToLinearFloat(rgba.Blue),
            ByteToUnit(rgba.Alpha))
        : Rgba8UNorm.ToRgba32Float(rgba);

    private static float ByteToUnit(byte value) =>
        RgbaColorConversions.UNorm8ToFloat(value);

    private static void DecodeSrgbColors(Span<Rgba8UNorm> pixels)
    {
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i].Red = DecodeSrgb(pixels[i].Red);
            pixels[i].Green = DecodeSrgb(pixels[i].Green);
            pixels[i].Blue = DecodeSrgb(pixels[i].Blue);
        }
    }

    private static byte DecodeSrgb(byte value) =>
        RgbaColorConversions.Srgb8ToLinearUNorm8(value);

    private static TextureFormat GetLumaFormat(PvrtcFormatInfo info) => info.VersionII
        ? TextureFormats.RgbaPvrtcII4BppUNorm
        : TextureFormats.RgbPvrtcI4BppUNorm;

    private static TextureFormat GetChromaFormat(PvrtcFormatInfo info)
    {
        if (info.VersionII)
        {
            return info.ChromaBitsPerPixel == 2
                ? TextureFormats.RgbaPvrtcII2BppUNorm
                : TextureFormats.RgbaPvrtcII4BppUNorm;
        }

        return info.ChromaBitsPerPixel == 2
            ? TextureFormats.RgbPvrtcI2BppUNorm
            : TextureFormats.RgbPvrtcI4BppUNorm;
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

    private static int WrapWordIndex(int wordCount, int word) => (word + wordCount) % wordCount;

    private static int GetWordWidth(byte bitsPerPixel) => bitsPerPixel == 2 ? 8 : 4;

    private static int GetWordCount(PvrtcFormatInfo info, int width, int height) =>
        checked((width / GetWordWidth(info.BitsPerPixel)) * (height / WordHeight));

    private static int GetEncodedByteCount(PvrtcFormatInfo info, int width, int height)
    {
        if (!info.IsHdr)
        {
            return GetPvrtcByteCount(info, width, height, info.BitsPerPixel);
        }

        return checked(
            GetPvrtcByteCount(info, width, height, 4) +
            GetPvrtcByteCount(info, width, height, info.ChromaBitsPerPixel));
    }

    private static int GetPvrtcByteCount(PvrtcFormatInfo info, int width, int height, byte bitsPerPixel)
    {
        var storageExtent = GetStorageExtent(info, width, height, bitsPerPixel);
        return checked((int)(((long)storageExtent.Width * storageExtent.Height * bitsPerPixel) / 8));
    }

    private static StorageExtent GetStorageExtent(PvrtcFormatInfo info, int width, int height, byte bitsPerPixel)
    {
        var wordWidth = GetWordWidth(bitsPerPixel);
        var minWordCount = info.VersionII ? 1 : 2;
        var storageWidth = info.VersionII ? RoundUp(width, wordWidth) : width;
        var storageHeight = info.VersionII ? RoundUp(height, WordHeight) : height;

        return new StorageExtent(
            Math.Max(storageWidth, wordWidth * minWordCount),
            Math.Max(storageHeight, WordHeight * minWordCount));
    }

    private static int RoundUp(int value, int alignment) =>
        checked(((value + alignment - 1) / alignment) * alignment);

    private static PvrtcFormatInfo GetFormatInfo(TextureFormat format)
    {
        if (format == TextureFormats.RgbPvrtcI2BppUNorm || format == TextureFormats.RgbPvrtcI2BppSrgb)
        {
            return new PvrtcFormatInfo(2, VersionII: false, HasAlpha: false, IsHdr: false, ChromaBitsPerPixel: 0);
        }

        if (format == TextureFormats.RgbaPvrtcI2BppUNorm || format == TextureFormats.RgbaPvrtcI2BppSrgb)
        {
            return new PvrtcFormatInfo(2, VersionII: false, HasAlpha: true, IsHdr: false, ChromaBitsPerPixel: 0);
        }

        if (format == TextureFormats.RgbPvrtcI4BppUNorm || format == TextureFormats.RgbPvrtcI4BppSrgb)
        {
            return new PvrtcFormatInfo(4, VersionII: false, HasAlpha: false, IsHdr: false, ChromaBitsPerPixel: 0);
        }

        if (format == TextureFormats.RgbaPvrtcI4BppUNorm || format == TextureFormats.RgbaPvrtcI4BppSrgb)
        {
            return new PvrtcFormatInfo(4, VersionII: false, HasAlpha: true, IsHdr: false, ChromaBitsPerPixel: 0);
        }

        if (format == TextureFormats.RgbaPvrtcII2BppUNorm || format == TextureFormats.RgbaPvrtcII2BppSrgb)
        {
            return new PvrtcFormatInfo(2, VersionII: true, HasAlpha: true, IsHdr: false, ChromaBitsPerPixel: 0);
        }

        if (format == TextureFormats.RgbaPvrtcII4BppUNorm || format == TextureFormats.RgbaPvrtcII4BppSrgb)
        {
            return new PvrtcFormatInfo(4, VersionII: true, HasAlpha: true, IsHdr: false, ChromaBitsPerPixel: 0);
        }

        if (format == TextureFormats.RgbPvrtcI6BppFloat)
        {
            return new PvrtcFormatInfo(6, VersionII: false, HasAlpha: false, IsHdr: true, ChromaBitsPerPixel: 2);
        }

        if (format == TextureFormats.RgbPvrtcI8BppFloat)
        {
            return new PvrtcFormatInfo(8, VersionII: false, HasAlpha: false, IsHdr: true, ChromaBitsPerPixel: 4);
        }

        if (format == TextureFormats.RgbPvrtcII6BppFloat)
        {
            return new PvrtcFormatInfo(6, VersionII: true, HasAlpha: false, IsHdr: true, ChromaBitsPerPixel: 2);
        }

        if (format == TextureFormats.RgbPvrtcII8BppFloat)
        {
            return new PvrtcFormatInfo(8, VersionII: true, HasAlpha: false, IsHdr: true, ChromaBitsPerPixel: 4);
        }

        throw CreateUnsupportedFormatException(format);
    }

    private static void ValidateDimensions(PvrtcFormatInfo info, int width, int height)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        if (!info.VersionII && (!IsPowerOfTwo(width) || !IsPowerOfTwo(height)))
        {
            throw new ArgumentException("PVRTC I textures must have power-of-two dimensions.");
        }
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

    private static void ValidateSourceLength(TextureFormat format, int width, int height, ReadOnlySpan<byte> source)
    {
        var requiredBytes = GetEncodedByteCount(format, width, height);
        if (source.Length < requiredBytes)
        {
            throw new ArgumentException("Source span is too small for the encoded texture.", nameof(source));
        }
    }

    private static void ValidateTexelSpan(int width, int height, int length, string parameterName)
    {
        var texelCount = checked(width * height);
        if (length < texelCount)
        {
            throw new ArgumentException("Pixel span is too small for the texture dimensions.", parameterName);
        }
    }

    private static bool IsSrgb(TextureFormat format) => format.ValueKind == TextureValueKind.Srgb;

    private static NotSupportedException CreateUnsupportedFormatException(TextureFormat format) =>
        new($"PVRTC texture codec does not support texture format '{format.Name}'.");

    private static int GridIndex(int x, int y) => (y * ModulationGridWidth) + x;

    private static int GetGrid(ref IntGrid grid, int x, int y) => grid[GridIndex(x, y)];

    private static void SetGrid(ref IntGrid grid, int x, int y, int value) => grid[GridIndex(x, y)] = value;

    private readonly record struct PvrtcFormatInfo(
        byte BitsPerPixel,
        bool VersionII,
        bool HasAlpha,
        bool IsHdr,
        byte ChromaBitsPerPixel);

    private readonly record struct StorageExtent(int Width, int Height);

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

        public Rgba8UNorm ToColor() => new(ClampByte(Red), ClampByte(Green), ClampByte(Blue), ClampByte(Alpha));

        private static byte ClampByte(int value)
        {
            if (value <= byte.MinValue)
            {
                return byte.MinValue;
            }

            return value >= byte.MaxValue ? byte.MaxValue : (byte)value;
        }
    }

    [InlineArray(ModulationGridWidth * ModulationGridHeight)]
    private struct IntGrid
    {
        private int _element0;
    }

    [InlineArray(32)]
    private struct PixelBlock
    {
        private Pixel128 _element0;
    }

    [InlineArray(32)]
    private struct ColorBlock
    {
        private Rgba8UNorm _element0;
    }
}
