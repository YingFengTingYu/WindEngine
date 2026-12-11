using System.Numerics;
using System.Runtime.InteropServices;
using BasisUniversal;
using TextureCompressor.Bitmaps;
using TextureCompressor.Colors;
using WindEngine.Assets;
using WindEngine.Build.Codecs;

namespace WindEngine.Build;

internal sealed class BundleImageCompiler(string defaultFormat, int maxTextureSize = 4096) : IResourceCompiler
{
    public string Type => "wind.image";
    public int FormatVersion => 1;
    public string CSharpType => "global::WindEngine.Image";

    internal static CompiledResource Encode(string id,string group,int width,int height,byte[] data,string encoding,IReadOnlyDictionary<string,string> properties)
        => EncodePixels(id, group, width, height, data, encoding, properties);

    internal static CompiledResource EncodePixels<T>(string id, string group, int width, int height, T[] data,
        string encoding, IReadOnlyDictionary<string, string> properties, int limit = 4096, bool atlasPage = false) where T : unmanaged, INumber<T>
    {
        if (width < 1 || width > limit || height < 1 || height > limit) throw new InvalidDataException($"Texture {id} ({width}x{height}) exceeds the {limit} pixel profile. Resize the sprite or import scenery as wind.tiled-image.");
        encoding = AssetTextureCodec.CanonicalName(encoding);
        var format = TextureCompressor.Formats.TextureFormatCatalog.Get(AssetTextureCodec.Format(encoding).Name);
        int PhysicalSize(int size, int blockSize)
        {
            if (AssetTextureCodec.IsPvrtc1(encoding)) return (int)BitOperations.RoundUpToPowerOf2((uint)size);
            // ASTC permits partial edge blocks. Its footprint need not divide the atlas extent.
            if (atlasPage && AssetTextureCodec.TryAstc(encoding, out _, out _)) return (int)BitOperations.RoundUpToPowerOf2((uint)size);
            int aligned = (size + blockSize - 1) / blockSize * blockSize;
            return atlasPage ? (int)BitOperations.RoundUpToPowerOf2((uint)aligned) : aligned;
        }
        int paddedWidth = PhysicalSize(width, format.BlockWidth);
        int paddedHeight = PhysicalSize(height, format.BlockHeight);
        if (AssetTextureCodec.TryAstc(encoding, out _, out bool hdr) && (paddedWidth > limit || paddedHeight > limit))
            return EncodePixels(id, group, width, height, data, hdr ? "astc4x4-hdr" : "astc4x4", properties, limit);

        if (paddedWidth != width || paddedHeight != height)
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
            var metadata = properties == null ? new Dictionary<string, string>() : new Dictionary<string, string>(properties);
            metadata["contentWidth"] = width.ToString(System.Globalization.CultureInfo.InvariantCulture);
            metadata["contentHeight"] = height.ToString(System.Globalization.CultureInfo.InvariantCulture);
            properties = metadata;
            data = padded;
            width = paddedWidth;
            height = paddedHeight;
        }
        if (typeof(T) == typeof(float))
        {
            var samples = (float[])(object)data;
            foreach (float sample in samples)
                if (!float.IsFinite(sample) || sample < 0 && encoding != "bc6h-sfloat")
                    throw new InvalidDataException($"Texture {id} contains an unrepresentable HDR sample for {encoding}.");
        }
        T opaqueAlpha = typeof(T) == typeof(byte) ? T.CreateChecked(255) : T.One;
        bool mipmaps = bool.Parse(properties?.GetValueOrDefault("mipmaps") ?? "false");
        if (encoding is "uastc" or "etc1s")
        {
            var options = new BasisEncoderOptions
            {
                Format = encoding == "etc1s" ? BasisTextureFormat.Etc1S : BasisTextureFormat.UastcLdr4x4,
                QualityLevel = 75, EffortLevel = 2, Flags = BasisCompressionFlags.Ktx2Output | (mipmaps ? BasisCompressionFlags.GenerateMipsClamp : BasisCompressionFlags.None)
            };
            bool opaque = true;
            for (int i = 3; i < data.Length; i += 4)
                if (data[i] != opaqueAlpha) { opaque = false; break; }
            return Basis(id, group, BasisUniversalCodec.EncodeKtx2((byte[])(object)data, width, height, options), properties, opaque ? "opaque" : "premultiplied");
        }
        if (format.AlphaBits == 0)
            for (int i = 3; i < data.Length; i += 4)
                if (data[i] != opaqueAlpha) throw new InvalidDataException($"Texture {id} has transparency that {encoding} cannot store.");
        var levels = new List<CompiledMip>();
        using var chain = mipmaps ? new MemoryStream() : null;
        while (true)
        {
            byte[] encoded;
            if (encoding == "rgba8888") encoded = (byte[])(object)data;
            else
            {
                if (typeof(T) == typeof(float))
                    encoded = TextureEncoders.Encode(encoding, format, new BitmapView<Rgba32Float>(MemoryMarshal.Cast<T, Rgba32Float>(data.AsSpan()), width, height));
                else
                {
                    var bytes = (byte[])(object)data;
                    if (encoding is "rgba5551" or "etc2-rgba1") bytes = PunchThroughAlpha(bytes);
                    encoded = TextureEncoders.Encode(encoding, format, new BitmapView<Rgba8UNorm>(MemoryMarshal.Cast<byte, Rgba8UNorm>(bytes.AsSpan()), width, height));
                }
            }
            levels.Add(new(width,height,chain?.Position ?? 0,encoded.Length,AssetTextureCodec.Pitch(encoding,width)));
            if (chain == null) return Result(id,group,encoded,encoding,properties,levels.ToArray());
            chain.Write(encoded);
            if (width == 1 && height == 1) break;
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
            data = smaller;
            width = nextWidth;
            height = nextHeight;
        }
        return Result(id,group,chain.ToArray(),encoding,properties,levels.ToArray());
    }

    private static byte[] PunchThroughAlpha(byte[] pixels)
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

    internal static CompiledResource Basis(string id,string group,byte[] data,IReadOnlyDictionary<string,string> properties, string alpha = null, int limit = 4096)
    {
        var layout = BasisContainer.Describe(data);
        if (layout.Mips[0].Width > limit || layout.Mips[0].Height > limit)
            throw new InvalidDataException($"Imported texture {id} exceeds the {limit} pixel profile.");
        return Result(id,group,data,layout.Encoding,properties,layout.Mips.Select(m => new CompiledMip(m.Width,m.Height,m.Offset,m.Length,m.RowPitch)).ToArray(), alpha ?? properties?.GetValueOrDefault("alpha") ?? "premultiplied");
    }

    private static CompiledResource Result(string id,string group,byte[] data,string encoding,IReadOnlyDictionary<string,string> properties,CompiledMip[] levels, string alpha = "premultiplied")
    {
        if (properties?.ContainsKey("fallback") == true) throw new InvalidDataException("Texture fallback is always RGBA4444. Remove the image's fallback property.");
        return new CompiledResource(id,group,"wind.image",1,data,properties)
        {
            Image = new(encoding,alpha,properties?.GetValueOrDefault("colorSpace") ?? "linear",levels)
        };
    }

    public CompiledResource Compile(ResourceBuildInput input) => Compile(input, atlasPage: false);

    internal CompiledResource Compile(ResourceBuildInput input, bool atlasPage)
    {
        atlasPage |= input.Properties.GetValueOrDefault("atlasPage") == "true";
        if (Path.GetExtension(input.SourceFile).Equals(".ktx2",StringComparison.OrdinalIgnoreCase))
        {
            if (input.Properties.GetValueOrDefault("alpha") is not ("opaque" or "premultiplied"))
                throw new InvalidDataException("Imported KTX2 textures must declare opaque or premultiplied alpha.");
            var result = Basis(input.Id,input.Group,File.ReadAllBytes(input.SourceFile),input.Properties, limit: maxTextureSize);
            var top = result.Image.Mips[0];
            if (atlasPage && (!BitOperations.IsPow2(top.Width) || !BitOperations.IsPow2(top.Height)))
                throw new InvalidDataException($"Re-encode KTX2 atlas page {input.Id} with power-of-two dimensions.");
            return result;
        }
        string encoding = AssetTextureCodec.CanonicalName((input.Properties.GetValueOrDefault("format") ?? defaultFormat).ToLowerInvariant());
        if (AssetTextureCodec.IsHdr(encoding))
        {
            var hdr = SourceImage.Read<float>(input.SourceFile);
            return EncodePixels(input.Id, input.Group, hdr.Width, hdr.Height, hdr.Data, encoding, input.Properties, maxTextureSize, atlasPage);
        }
        var decoded = SourceImage.Read<byte>(input.SourceFile);
        return EncodePixels(input.Id, input.Group, decoded.Width, decoded.Height, decoded.Data, encoding, input.Properties, maxTextureSize, atlasPage);
    }
}
