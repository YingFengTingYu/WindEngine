using WindEngine.Graphics.Imaging;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Textures.Upload;

namespace WindEngine.Textures.Pixels;

internal static class PixelConverter
{
    internal static ReadOnlyMemory<byte> PrepareLayout(TexturePlan plan, ReadOnlyMemory<byte> source,
        Memory<byte> storage = default)
    {
        string from = plan.StorageEncoding, to = plan.UploadEncoding;
        if (from == to) return source;

        // An exclusive input may be swizzled or expanded in place. Shared bytes stay read-only.
        bool inPlace = storage.Length >= plan.Capacity && source.Equals((ReadOnlyMemory<byte>)storage[..source.Length]);
        var data = inPlace ? storage[..plan.UploadLength] : GC.AllocateUninitializedArray<byte>(plan.UploadLength).AsMemory();
        if (ReferenceEquals(plan.StorageLevels, plan.UploadLevels))
        {
            if (!inPlace) source.CopyTo(data);
            foreach (var mip in plan.StorageLevels)
            {
                var pixels = data.Span.Slice((int)mip.Offset, mip.Length);
                if (from == "rgba8888") SwapRedBlue(pixels);
                else
                {
                    var words = MemoryMarshal.Cast<byte, ushort>(pixels);
                    // Storage and the driver-facing layout both use little-endian packed words.
                    if (!BitConverter.IsLittleEndian) BinaryPrimitives.ReverseEndianness(words, words);
                    ReorderWords(words, to);
                    if (!BitConverter.IsLittleEndian) BinaryPrimitives.ReverseEndianness(words, words);
                }
            }
            return data;
        }

        if (inPlace)
        {
            // Compact gaps toward byte zero in physical order before expanding in the opposite direction.
            for (int index = 0; index < plan.StorageLevels.Length; index++)
            {
                int i = plan.PhysicalOrder?[index] ?? index;
                var mip = plan.StorageLevels[i];
                int packedOffset = (int)plan.UploadLevels[i].Offset / 2;
                if (mip.Offset != packedOffset)
                    source.Span.Slice((int)mip.Offset, mip.Length).CopyTo(data.Span[packedOffset..]);
            }
        }
        for (int index = plan.StorageLevels.Length - 1; index >= 0; index--)
        {
            int i = plan.PhysicalOrder?[index] ?? index;
            var mip = plan.StorageLevels[i];
            var target = plan.UploadLevels[i];
            var pixels = inPlace ? data.Span.Slice((int)target.Offset / 2, mip.Length) : source.Span.Slice((int)mip.Offset, mip.Length);
            var words = MemoryMarshal.Cast<byte, ushort>(pixels);
            var dest = data.Span.Slice((int)target.Offset, target.Length);
            // Read each word before writing its expanded pixel, including when the spans overlap.
            Expand(words, dest, from, to == "bgra8888", fromLittleEndianBytes: true);
        }
        return data;
    }

    private static void ReorderWords(Span<ushort> words, string layout)
    {
        switch (layout)
        {
            case "argb1555":
                for (int i = 0; i < words.Length; i++) words[i] = (ushort)((words[i] >> 1) | (words[i] << 15));
                break;
            case "argb4444":
                for (int i = 0; i < words.Length; i++)
                    words[i] = (ushort)((words[i] >> 4) | (words[i] << 12));
                break;
            case "bgra4444":
                for (int i = 0; i < words.Length; i++)
                {
                    int w = words[i];
                    words[i] = (ushort)((w & 0x0F0F) | ((w & 0x00F0) << 8) | ((w & 0xF000) >> 8));
                }
                break;
            case "bgr565":
                for (int i = 0; i < words.Length; i++)
                {
                    int w = words[i];
                    words[i] = (ushort)((w & 0x07E0) | ((w & 31) << 11) | (w >> 11));
                }
                break;
            default: throw new InvalidOperationException("Unsupported packed pixel layout.");
        }
    }

    internal static byte[] ExpandPackedPixels(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int count = checked(width * height);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, count);
        string encoding = format switch
        {
            PixelFormat.kPixelFormat_RGB565 => "rgb565",
            PixelFormat.kPixelFormat_RGBA5551 => "rgba5551",
            PixelFormat.kPixelFormat_RGBA4444 => "rgba4444",
            _ => throw new NotSupportedException($"Unsupported packed pixel format: {format}.")
        };
        byte[] result = GC.AllocateUninitializedArray<byte>(checked(count * 4));
        Expand(pixels[..count], result, encoding, false);
        return result;
    }

    internal static void DecodePackedPixels(string encoding, ReadOnlySpan<byte> source, Span<byte> target) =>
        Expand(MemoryMarshal.Cast<byte, ushort>(source), target, encoding, false, fromLittleEndianBytes: true);

    private static void Expand(ReadOnlySpan<ushort> source, Span<byte> dest, string encoding, bool bgra, bool fromLittleEndianBytes = false)
    {
        // Reversed storage swaps R/B once. ARGB puts the alpha field at the high end.
        int red = bgra ^ (encoding is "bgr565" or "bgra4444") ? 2 : 0, blue = 2 - red;
        bool rgb565 = encoding is "rgb565" or "bgr565";
        bool fiveBits = encoding is "rgba5551" or "argb1555";
        int shift = encoding switch { "argb1555" => 1, "argb4444" => 4, _ => 0 };
        for (int i = source.Length - 1; i >= 0; i--)
        {
            int word = !BitConverter.IsLittleEndian && fromLittleEndianBytes
                ? BinaryPrimitives.ReverseEndianness(source[i]) : source[i];
            if (shift != 0) word = ((word << shift) & 0xffff) | (word >> (16 - shift));
            int offset = i * 4;
            if (rgb565)
            {
                int r = word >> 11, g = (word >> 5) & 63, b = word & 31;
                dest[offset + red] = (byte)((r << 3) | (r >> 2));
                dest[offset + 1] = (byte)((g << 2) | (g >> 4));
                dest[offset + blue] = (byte)((b << 3) | (b >> 2));
                dest[offset + 3] = 255;
            }
            else if (fiveBits)
            {
                dest[offset + red] = ExpandFive(word >> 11);
                dest[offset + 1] = ExpandFive(word >> 6);
                dest[offset + blue] = ExpandFive(word >> 1);
                dest[offset + 3] = (byte)((word & 1) * 255);
            }
            else
            {
                dest[offset + red] = ExpandNibble(word >> 12);
                dest[offset + 1] = ExpandNibble(word >> 8);
                dest[offset + blue] = ExpandNibble(word >> 4);
                dest[offset + 3] = ExpandNibble(word);
            }
        }
    }

    private static byte ExpandFive(int value) => (byte)(((value & 31) << 3) | ((value & 31) >> 2));

    internal static void SwapRedBlue(Span<byte> pixels)
    {
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
    }


    private static byte ExpandNibble(int value)
    {
        int nibble = value & 15;
        return (byte)((nibble << 4) | nibble);
    }
}
