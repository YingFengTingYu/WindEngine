#nullable enable annotations
using System.Diagnostics.CodeAnalysis;
using StbImageSharp;
using WindEngine.IO;
using System.Buffers.Binary;

namespace WindEngine.Graphics.Imaging
{
    public static class ImagePixels
    {
        internal static byte[] GetRgbaBytes(byte[] data, int width, int height)
        {
            int byteCount = checked(width * height * 4);
            if (data.Length == byteCount) return data;
            byte[] rgba = new byte[byteCount];
            data.AsSpan(0, Math.Min(byteCount, data.Length)).CopyTo(rgba);
            return rgba;
        }

        internal static void CopyUpload(Array data, Rect region, int stride, Span<byte> rgba)
        {
            for (int y = 0; y < region.Height; y++)
            {
                int offset = y * region.Width;
                var row = rgba.Slice(((region.Y + y) * stride + region.X) * 4, region.Width * 4);
                if (data is byte[] bytes)
                    bytes.AsSpan(offset * 4, row.Length).CopyTo(row);
                else if (data is int[] packed)
                {
                    for (int x = 0; x < region.Width; x++)
                        BinaryPrimitives.WriteInt32LittleEndian(row[(x * 4)..], packed[offset + x]);
                }
                else
                {
                    var rgb = (ushort[])data;
                    for (int x = 0, dst = 0; x < region.Width; x++, dst += 4)
                    {
                        int pixel = rgb[offset + x];
                        row[dst] = (byte)((pixel >> 11) * 255 / 31);
                        row[dst + 1] = (byte)(((pixel >> 5) & 63) * 255 / 63);
                        row[dst + 2] = (byte)((pixel & 31) * 255 / 31);
                        row[dst + 3] = 255;
                    }
                }
            }
        }

        public static bool TryDecode(ReadOnlyMemory<byte> bytes, out int width, out int height,
            [NotNullWhen(true)] out int[]? pixels, [NotNullWhen(false)] out string? error)
        {
            width = height = 0;
            pixels = null;
            error = null;
            try
            {
                using ReadOnlyMemoryStream stream = new(bytes);
                ImageResult decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
                pixels = new int[checked(decoded.Width * decoded.Height)];
                for (int i = 0; i < pixels.Length; i++)
                {
                    int p = i * 4;
                    pixels[i] = decoded.Data[p + 3] << 24 | decoded.Data[p] << 16 | decoded.Data[p + 1] << 8 | decoded.Data[p + 2];
                }

                width = decoded.Width;
                height = decoded.Height;
                return true;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                error = exception.Message;
                return false;
            }
        }
    }
}
