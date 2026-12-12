using StbImageSharp;
using WindEngine.Resources;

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

        public static bool TryDecode(ReadOnlyMemory<byte> bytes, out int width, out int height, out int[] pixels, out string error)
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
