#nullable enable annotations
using WindEngine.Assets.Catalog;
using WindEngine.Graphics.Imaging;
using WindEngine.Textures;

namespace WindEngine.Resources.Loaders;

internal sealed class TiledImageLoader : IResourceLoader<TiledImage>
{
    public string Type => "wind.tiled-image";
    public int FormatVersion => 1;
    public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;
    public TiledImage Load(ResourceLoadContext context, ResourcePayload payload)
    {
        var layout = AssetMetadata.ReadTiles(payload.Bytes.Span);
        if (layout?.Tiles == null || layout.Width <= 0 || layout.Height <= 0) throw new InvalidDataException("Invalid tiled image.");
        var pages = new Image[layout.Tiles.Length];
        for (int i = 0; i < pages.Length; i++)
        {
            var t = layout.Tiles[i];
            var page = context.Require<Image>(context.Resolve(t.Image));
            if (t.Width < 1 || t.Height < 1 || t.X < 0 || t.Y < 0 || t.X > layout.Width-t.Width || t.Y > layout.Height-t.Height ||
                t.SourceX < 0 || t.SourceY < 0 || t.SourceX > page.Width-t.Width || t.SourceY > page.Height-t.Height)
                throw new InvalidDataException("Tile is outside its texture or logical image.");
            pages[i] = page;
        }
        return new TiledImage(layout, pages);
    }
}
