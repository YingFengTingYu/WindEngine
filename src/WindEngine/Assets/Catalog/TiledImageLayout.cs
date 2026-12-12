namespace WindEngine.Assets.Catalog;

public sealed record AssetTile(string Image, int X, int Y, int Width, int Height, int SourceX, int SourceY);
public sealed record TiledImageLayout(int Width, int Height, AssetTile[] Tiles);
