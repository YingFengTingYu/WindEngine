using System.Numerics;

namespace WindEngine.Build.Textures;

internal static class TexturePixels
{
    internal static T[] Pad<T>(T[] data, int width, int height, int paddedWidth, int paddedHeight)
    {
        // Pad the base before building mips so the same content UVs apply at every level.
        var padded = new T[checked(paddedWidth * paddedHeight * 4)];
        for (int y = 0; y < paddedHeight; y++)
        {
            var row = data.AsSpan(Math.Min(y, height - 1) * width * 4, width * 4);
            var dest = padded.AsSpan(y * paddedWidth * 4, paddedWidth * 4);
            row.CopyTo(dest);
            for (int x = width; x < paddedWidth; x++) row[^4..].CopyTo(dest[(x * 4)..]);
        }
        return padded;
    }

    internal static (int Width, int Height) ScaledDimensions(int width, int height, int limit)
    {
        int longest = Math.Max(width, height);
        int Size(int value) => (int)(((long)value * limit + longest - 1) / longest);
        return (Size(width), Size(height));
    }

    // Box filter premultiplied samples before format padding. Round the short side up
    // so the final fractional texel is present for the logical drawing rectangle.
    internal static SourceImage.Pixels<T> Resize<T>(SourceImage.Pixels<T> source, int limit) where T : unmanaged, INumber<T>
    {
        int longest = Math.Max(source.Width, source.Height);
        var (width, height) = ScaledDimensions(source.Width, source.Height, limit);
        T[] pixels = new T[checked(width * height * 4)];
        for (int y = 0; y < height; y++)
        {
            long top = (long)y * longest, bottom = Math.Min(top + longest, (long)source.Height * limit);
            for (int x = 0; x < width; x++)
            {
                long left = (long)x * longest, right = Math.Min(left + longest, (long)source.Width * limit);
                for (int c = 0; c < 4; c++)
                {
                    double sum = 0;
                    for (int sy = (int)(top / limit); (long)sy * limit < bottom; sy++)
                    {
                        long dy = Math.Min(bottom, (sy + 1L) * limit) - Math.Max(top, (long)sy * limit);
                        for (int sx = (int)(left / limit); (long)sx * limit < right; sx++)
                        {
                            long dx = Math.Min(right, (sx + 1L) * limit) - Math.Max(left, (long)sx * limit);
                            sum += double.CreateChecked(source.Data[(sy * source.Width + sx) * 4 + c]) * dx * dy;
                        }
                    }
                    double value = sum / ((right - left) * (bottom - top));
                    pixels[(y * width + x) * 4 + c] = T.CreateTruncating(typeof(T) == typeof(byte) ? Math.Round(value) : value);
                }
            }
        }
        return new(width, height, pixels);
    }

    internal static T[] NextMip<T>(T[] data, ref int width, ref int height) where T : unmanaged, INumber<T>
    {
        int nextWidth = Math.Max(1,width/2), nextHeight = Math.Max(1,height/2);
        T[] smaller = new T[nextWidth*nextHeight*4];
        for (int y = 0; y < nextHeight; y++)
            for (int x = 0; x < nextWidth; x++)
                for (int channel = 0; channel < 4; channel++)
                {
                    double sum = 0;
                    int count = 0;
                    for (int sy = y*height/nextHeight; sy < (y+1)*height/nextHeight; sy++)
                        for (int sx = x*width/nextWidth; sx < (x+1)*width/nextWidth; sx++)
                        {
                            sum += double.CreateChecked(data[(sy*width+sx)*4+channel]);
                            count++;
                        }
                    smaller[(y*nextWidth+x)*4+channel] = T.CreateTruncating((sum + (typeof(T) == typeof(byte) ? count/2 : 0)) / count);
                }
        width = nextWidth;
        height = nextHeight;
        return smaller;
    }

    internal static byte[] PunchThroughAlpha(byte[] pixels)
    {
        byte[] result = pixels;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i+3];
            if (alpha is 0 or 255) continue;
            if (ReferenceEquals(result, pixels)) result = (byte[])pixels.Clone();
            for (int c = 0; c < 3; c++)
                result[i+c] = alpha < 128 ? (byte)0 : (byte)Math.Min(255, (pixels[i+c]*255 + alpha/2)/alpha);
            result[i+3] = alpha < 128 ? (byte)0 : (byte)255;
        }
        return result;
    }
}
