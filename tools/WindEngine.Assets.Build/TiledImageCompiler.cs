using WindEngine.Assets.Catalog;
using System.Globalization;
using System.Numerics;
using WindEngine.Build.Codecs;
using WindEngine.Textures;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;

namespace WindEngine.Build;

internal static class TiledImageCompiler
{
    internal static IEnumerable<CompiledResource> Compile(ResourceBuildInput input,string defaultFormat, int limit = 4096)
    {
        string encoding = TextureFormatInfo.CanonicalName((input.Properties.GetValueOrDefault("format") ?? defaultFormat).ToLowerInvariant());
        return TextureEncoders.IsHdr(encoding) ? Tiles<float>(input, encoding, limit) : Tiles<byte>(input, encoding, limit);
    }

    private static IEnumerable<CompiledResource> Tiles<T>(ResourceBuildInput input, string encoding, int limit) where T : unmanaged, INumber<T>
    {
        var image = SourceImage.Read<T>(input.SourceFile);
        int pageSize = input.Properties.TryGetValue("maxSize", out string value) ? int.Parse(value, CultureInfo.InvariantCulture) : limit;
        if (pageSize is < 4 or > TextureLayout.MaxSide) throw new InvalidDataException("Invalid tiled image page size.");
        var tiles = new List<AssetTile>();
        int span = Math.Min(pageSize, limit) - 2;
        for (int y=0; y<image.Height; y+=span)
            for (int x=0; x<image.Width; x+=span)
            {
                int width = Math.Min(span,image.Width-x), height = Math.Min(span,image.Height-y);
                int pitch = checked((width+2)*4);
                T[] pixels = new T[checked(pitch*(height+2))];
                for (int row=-1; row<=height; row++)
                {
                    int start = Math.Clamp(y+row,0,image.Height-1)*image.Width, target = (row+1)*pitch;
                    image.Data.AsSpan((start+Math.Max(0,x-1))*4,4).CopyTo(pixels.AsSpan(target));
                    image.Data.AsSpan((start+x)*4,width*4).CopyTo(pixels.AsSpan(target+4));
                    image.Data.AsSpan((start+Math.Min(image.Width-1,x+width))*4,4).CopyTo(pixels.AsSpan(target+4+width*4));
                }
                string page = input.Id+"__tile"+tiles.Count.ToString(CultureInfo.InvariantCulture);
                tiles.Add(new(page,x,y,width,height,1,1));
                yield return BundleImageCompiler.EncodePixels(page,input.Group,width+2,height+2,pixels,encoding,input.Properties,limit);
            }
        var layout = new TiledImageLayout(image.Width,image.Height,tiles.ToArray());
        yield return new(input.Id,input.Group,"wind.tiled-image",1,AssetMetadata.WriteTiles(layout),
            Dependencies:tiles.Select(t=>t.Image).ToArray());
    }
}
