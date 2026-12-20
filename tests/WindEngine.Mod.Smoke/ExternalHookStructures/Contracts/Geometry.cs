using System.Runtime.InteropServices;

namespace Geometry;

// Constructor order differs from declaration order, including two same-typed values.
public readonly struct Tile(bool lit, int row, int column)
{
    public int Column { get; } = column;
    public int Row => row;
    public readonly bool Lit = lit;
}

// These are legal dependencies until one appears in a hook signature.
public readonly struct WrongName(int value)
{
    public readonly int Width = value;
}

public readonly struct WrongType(long width)
{
    public int Width { get; } = (int)width;
}

public readonly struct Ambiguous(int width, bool lit)
{
    public readonly int Width = width;
    public readonly bool Lit = lit;
    public Ambiguous(bool lit, int width) : this(width, lit) { }
}

public readonly struct Collision(int x, int y)
{
    public readonly int X = x;
    public int x { get; } = y;
}

public readonly struct Reference(string label)
{
    public string Label { get; } = label;
}

public readonly struct Hidden(int width)
{
    public int Width => 1;
    private readonly int secret = width + 1;
    public int ReadSecret() => secret;
}

public readonly struct NonPublic
{
    public readonly int Width;
    internal NonPublic(int width) => Width = width;
}

public readonly struct Nested(Tile tile)
{
    public readonly Tile Tile = tile;
}

public enum Axis { X, Y }

[System.Runtime.CompilerServices.InlineArray(2)]
public struct Coordinates
{
    private int element;
}

public readonly ref struct Borrowed(int width)
{
    public readonly int Width = width;
}

[StructLayout(LayoutKind.Explicit)]
public struct Overlap
{
    [FieldOffset(0)] public int X;
    [FieldOffset(0)] public int Y;
}
