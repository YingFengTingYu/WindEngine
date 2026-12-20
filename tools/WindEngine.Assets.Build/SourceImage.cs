using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using StbImageSharp;

namespace WindEngine.Build;

internal static class SourceImage
{
    internal readonly record struct Pixels<T>(int Width, int Height, T[] Data);

    internal static Pixels<T> Read<T>(string path) where T : unmanaged, INumber<T>
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".hdr" or ".pfm")
        {
            if (typeof(T) != typeof(float))
                throw new InvalidDataException("HDR sources require BC6H or an ASTC HDR output format.");
            using var stream = File.OpenRead(path);
            if (extension == ".pfm")
            {
                var pfm = ReadPortableFloatMap(stream);
                return new(pfm.Width, pfm.Height, (T[])(object)pfm.Data);
            }
            var hdr = ImageResultFloat.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            return new(hdr.Width, hdr.Height, (T[])(object)hdr.Data);
        }
        var image = Decode(path);
        if (typeof(T) == typeof(byte)) return new(image.Width,image.Height,(T[])(object)image.Data);
        var data = new T[image.Data.Length];
        for (int i = 0; i < data.Length; i++) data[i] = T.CreateChecked(image.Data[i] / 255f);
        return new(image.Width,image.Height,data);
    }

    internal static (int Width, int Height) Dimensions(string path)
    {
        using var stream = File.OpenRead(path);
        if (Path.GetExtension(path).Equals(".pfm", StringComparison.OrdinalIgnoreCase))
        {
            var header = PortableFloatMapHeader(stream);
            return (header.Width, header.Height);
        }
        if (ImageInfo.FromStream(stream) is not { Width: > 0, Height: > 0 } info)
            throw new InvalidDataException($"Cannot determine image dimensions for {path}.");
        return (info.Width, info.Height);
    }

    private static (int Width, int Height, int Channels, float Scale) PortableFloatMapHeader(FileStream stream)
    {
        string Line()
        {
            var text = new StringBuilder();
            while (text.Length < 256)
            {
                int c = stream.ReadByte();
                if (c < 0) throw new EndOfStreamException();
                if (c == '\n') return text.ToString().Trim();
                text.Append((char)c);
            }
            throw new InvalidDataException("Invalid PFM header.");
        }
        string magic = Line();
        int channels = magic switch { "PF" => 3, "Pf" => 1, _ => throw new InvalidDataException("Invalid PFM type.") };
        var size = Line().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (size.Length != 2 || !int.TryParse(size[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width) ||
            !int.TryParse(size[1], NumberStyles.None, CultureInfo.InvariantCulture, out int height) || width < 1 || height < 1 ||
            !float.TryParse(Line(), NumberStyles.Float, CultureInfo.InvariantCulture, out float scale) || !float.IsFinite(scale) || scale == 0 ||
            stream.Length - stream.Position != checked((long)width * height * channels * sizeof(float)))
            throw new InvalidDataException("Invalid PFM dimensions, scale or payload length.");
        return (width, height, channels, scale);
    }

    // PFM can express negative RGB values used by signed BC6H. Rows are stored bottom first.
    private static Pixels<float> ReadPortableFloatMap(FileStream stream)
    {
        var (width, height, channels, scale) = PortableFloatMapHeader(stream);
        var pixels = new float[checked(width * height * 4)];
        byte[] row = new byte[checked(width * channels * sizeof(float))];
        for (int y = height-1; y >= 0; y--)
        {
            stream.ReadExactly(row);
            for (int x = 0; x < width; x++)
            {
                int pixel = (y*width+x)*4;
                for (int c = 0; c < 3; c++)
                {
                    var sample = row.AsSpan((x*channels + (channels == 1 ? 0 : c))*sizeof(float));
                    pixels[pixel+c] = MathF.Abs(scale) * (scale < 0 ? BinaryPrimitives.ReadSingleLittleEndian(sample) : BinaryPrimitives.ReadSingleBigEndian(sample));
                }
                pixels[pixel+3] = 1;
            }
        }
        return new(width,height,pixels);
    }

    internal static ImageResult Decode(string path)
    {
        using FileStream stream = File.OpenRead(path);
        ImageResult image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        // Engine vertices, textures and blend equations all use premultiplied alpha.
        for (int offset = 0; offset < image.Data.Length; offset += 4)
        {
            int alpha = image.Data[offset + 3];
            for (int channel = 0; channel < 3; channel++)
            {
                image.Data[offset + channel] = (byte)((image.Data[offset + channel] * alpha + 127) / 255);
            }
        }

        return image;
    }
}
