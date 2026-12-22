using WindEngine.Assets.Catalog;
using WindEngine.Graphics.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using BasisUniversal;
using TextureCompressor.Bitmaps;
using TextureCompressor.Colors;
using WindEngine.Textures;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Basis;
using WindEngine.Build.Codecs;
using WindEngine.Build.Textures;

namespace WindEngine.Build;

internal sealed class BundleImageCompiler(string defaultFormat, int maxTextureSize = 4096) : IResourceCompiler
{
    public string Type => "wind.image";
    public int FormatVersion => 1;
    public string CSharpType => "global::WindEngine.Graphics.Imaging.Image";

    internal static CompiledResource Encode(string id,string group,int width,int height,byte[] data,string encoding,IReadOnlyDictionary<string,string> properties)
        => EncodePixels(id, group, width, height, data, encoding, properties);

    internal static CompiledResource EncodePixels<T>(string id, string group, int width, int height, T[] data,
        string encoding, IReadOnlyDictionary<string, string> properties, int limit = 4096, bool atlasPage = false) where T : unmanaged, INumber<T>
    {
        var layout = TextureBuildLayout.Create(id, width, height, encoding, limit, atlasPage);
        encoding = layout.Encoding;
        var format = layout.Format;
        int paddedWidth = layout.Width, paddedHeight = layout.Height;
        if (paddedWidth != width || paddedHeight != height)
        {
            var padded = TexturePixels.Pad(data, width, height, paddedWidth, paddedHeight);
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
            return Basis(id, group, BasisUniversalCodec.EncodeKtx2((byte[])(object)data, width, height, options), properties, opaque ? "opaque" : "premultiplied", limit);
        }
        if (format.AlphaBits == 0)
            for (int i = 3; i < data.Length; i += 4)
                if (data[i] != opaqueAlpha) throw new InvalidDataException($"Texture {id} has transparency that {encoding} cannot store.");
        var levels = new List<CompiledMip>();
        using var chain = mipmaps ? new MemoryStream() : null;
        while (true)
        {
            byte[] encoded = EncodeLevel(data, width, height, encoding, format);
            levels.Add(new(width,height,chain?.Position ?? 0,encoded.Length,TextureLayout.Pitch(encoding,width)));
            if (chain == null) return Result(id,group,encoded,encoding,properties,levels.ToArray());
            chain.Write(encoded);
            if (width == 1 && height == 1) break;
            data = TexturePixels.NextMip(data, ref width, ref height);
        }
        return Result(id,group,chain.ToArray(),encoding,properties,levels.ToArray());
    }

    private static byte[] EncodeLevel<T>(T[] data, int width, int height, string encoding,
        TextureCompressor.Formats.TextureFormat format) where T : unmanaged
    {
        if (encoding == "rgba8888") return (byte[])(object)data;
        if (typeof(T) == typeof(float))
            return TextureEncoders.Encode(encoding, format,
                new BitmapView<Rgba32Float>(MemoryMarshal.Cast<T, Rgba32Float>(data.AsSpan()), width, height));
        var bytes = (byte[])(object)data;
        if (encoding is "rgba5551" or "etc2-rgba1") bytes = TexturePixels.PunchThroughAlpha(bytes);
        return TextureEncoders.Encode(encoding, format,
            new BitmapView<Rgba8UNorm>(MemoryMarshal.Cast<byte, Rgba8UNorm>(bytes.AsSpan()), width, height));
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
        if (properties?.ContainsKey("fallback") == true) throw new InvalidDataException("Texture fallback is automatic. Remove the image's fallback property.");
        return new CompiledResource(id,group,"wind.image",1,data,properties)
        {
            Image = new(encoding,alpha,properties?.GetValueOrDefault("colorSpace") ?? "linear",levels)
        };
    }

    public CompiledResource Compile(ResourceBuildInput input) => Compile(input, atlasPage: false);

    internal int LimitFor(ResourceBuildInput input)
    {
        int limit = maxTextureSize;
        if (input.Properties.TryGetValue("maxSize", out var size))
        {
            if (!int.TryParse(size, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int requested)
                || requested < 4 || requested > TextureLayout.MaxSide || !BitOperations.IsPow2(requested))
                throw new InvalidDataException($"Invalid maxSize for {input.Id}. Expected a power of two from 4 to {TextureLayout.MaxSide}.");
            limit = Math.Min(requested, limit);
        }
        return limit;
    }

    internal CompiledResource Compile(ResourceBuildInput input, bool atlasPage)
    {
        var layout = ImageLayout.Read(input.Id, input.Properties);
        atlasPage |= input.Properties.GetValueOrDefault("atlasPage") == "true";
        int limit = LimitFor(input);
        string oversize = input.Properties.GetValueOrDefault("oversize") ?? "error";
        if (oversize is not ("error" or "resize"))
            throw new InvalidDataException($"Unknown oversize policy '{oversize}' for {input.Id}. Use error, resize or declare a wind.tiled-image.");
        if (Path.GetExtension(input.SourceFile).Equals(".ktx2",StringComparison.OrdinalIgnoreCase))
        {
            if (input.Properties.GetValueOrDefault("alpha") is not ("opaque" or "premultiplied"))
                throw new InvalidDataException("Imported KTX2 textures must declare opaque or premultiplied alpha.");
            var result = Basis(input.Id,input.Group,File.ReadAllBytes(input.SourceFile),input.Properties, limit: limit);
            var top = result.Image.Mips[0];
            if (atlasPage && (!BitOperations.IsPow2(top.Width) || !BitOperations.IsPow2(top.Height)))
                throw new InvalidDataException($"Re-encode KTX2 atlas page {input.Id} with power-of-two dimensions.");
            return result;
        }
        string encoding = TextureFormatInfo.CanonicalName((input.Properties.GetValueOrDefault("format") ?? defaultFormat).ToLowerInvariant());
        return TextureEncoders.IsHdr(encoding) ? EncodeSource<float>() : EncodeSource<byte>();

        CompiledResource EncodeSource<T>() where T : unmanaged, INumber<T>
        {
            var source = SourceImage.Read<T>(input.SourceFile);
            var properties = input.Properties;
            if (Math.Max(source.Width, source.Height) > limit && oversize == "resize")
            {
                if (atlasPage)
                    throw new InvalidDataException($"Cannot resize pre-authored atlas page {input.Id}. Supply a matching atlas and page.");
                if (layout.LogicalWidth == null)
                {
                    var resized = new Dictionary<string, string>(input.Properties);
                    (layout with { LogicalWidth = source.Width, LogicalHeight = source.Height }).Write(resized);
                    properties = resized;
                }
                source = TexturePixels.Resize(source, limit);
            }
            return EncodePixels(input.Id, input.Group, source.Width, source.Height, source.Data, encoding, properties, limit, atlasPage);
        }
    }
}
