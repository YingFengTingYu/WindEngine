#nullable enable annotations
using WindEngine.Assets.Catalog;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;

namespace WindEngine.Textures;

/// <summary>Large background or illustration with a single logical coordinate space.</summary>
public sealed class TiledImage
{
    private readonly TiledImageLayout layout;
    private readonly Image[] pages;
    public int Width => layout.Width;
    public int Height => layout.Height;

    internal TiledImage(TiledImageLayout layout, Image[] pages) { this.layout = layout; this.pages = pages; }

    public void Draw(DrawingContext graphics, int x, int y)
    {
        for (int i = 0; i < pages.Length; i++)
        {
            var tile = layout.Tiles[i];
            graphics.DrawImage(pages[i], x + tile.X, y + tile.Y, new Rect(tile.SourceX, tile.SourceY, tile.Width, tile.Height));
        }
    }
}
