namespace WindEngine.Fonts.OpenType;

internal readonly record struct TrueTypePhantomPoints(float Left, float Right, float Top, float Bottom)
{
    internal Vector2 this[int index] => index switch
    {
        0 => new(Left, 0),
        1 => new(Right, 0),
        2 => new(0, Top),
        3 => new(0, Bottom),
        _ => throw new InvalidDataException("Invalid TrueType composite point attachment.")
    };

    internal static TrueTypePhantomPoints Read(OpenTypeTables tables, int glyph, FontTable outline)
    {
        int minX = outline.Empty ? 0 : outline.I16(2);
        int maxY = outline.Empty ? 0 : outline.I16(8);
        int left = minX - tables.Bearing(glyph, false);
        int top = tables["vmtx"].Empty ? tables["hhea"].I16(4) : maxY + tables.Bearing(glyph, true);
        return new(left, left + tables.Advance(glyph), top, top - tables.Advance(glyph, true));
    }
}
