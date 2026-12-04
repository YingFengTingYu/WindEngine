using WindEngine.Mod;

namespace VertexGame;

public readonly struct Vertex(float x, double y, bool lit, ushort tile, long serial)
{
    public readonly float X = x;
    public readonly double Y = y;
    public readonly bool Lit = lit;
    public readonly ushort Tile = tile;
    public readonly long Serial = serial;
}

public sealed class Board
{
    public int Moves { get; private set; }

    [ModHook("board.move")]
    public Vertex Move(Vertex position, int speed)
    {
        Moves++;
        return new Vertex(position.X + speed, position.Y + 1, !position.Lit, (ushort)(position.Tile + 1), position.Serial + 1);
    }
}
