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
