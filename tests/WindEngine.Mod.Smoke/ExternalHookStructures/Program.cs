using Geometry;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Mod;
using WindEngine.Mod.Lua;

var assembly = typeof(Board).Assembly;
if (typeof(Rect).Assembly == assembly || typeof(Rect).Assembly.GetName().Name != "WindEngine" ||
    typeof(Tile).Assembly == assembly || typeof(Tile).Assembly.GetName().Name != "GeometryContracts")
    throw new InvalidOperationException("Expected geometry from two referenced DLLs.");

var board = new Board();
var rect = new Rect(1, 2, 3, 4);
var point = new Point(10, 20);
var tint = new Color(7, 8, 9, 0);
CheckOriginal();
using (var session = new ModSession(assembly))
{
    session.Reload(new LuaModBackend(), ModPackage.FromText("geometry.lua", """
        hook("move", function(r, p)
          if r.X ~= 1 or r.Y ~= 2 or r.Width ~= 3 or r.Height ~= 4 or p.X ~= 10 then error("geometry input") end
          r.X = 999
          local moved = proceed()
          moved.Width = moved.Width + p.Y
          return moved
        end)
        hook("resize", function(a, b)
          return { X = a.X, Y = a.Y, Width = b.Width, Height = b.Height }
        end)
        hook("float", function(r, p)
          local moved = proceed()
          moved.Height = r.Height + p.Y
          return moved
        end)
        hook("tint", function(c)
          local result = proceed()
          if c.Alpha ~= 0 or result.Alpha ~= 0 then error("lost transparent input") end
          result.Blue = c.Red + 10
          return result
        end)
        hook("tile", function(t)
          if t.Row ~= 6 or t.Column ~= 2 or not t.Lit then error("getter input") end
          local r = proceed()
          r.Column = r.Column + 3
          r.Lit = false
          return r
        end)
        """));

    Check(board.Move(rect, point) == new Rect(11, 22, 23, 4), "move");
    Check(Board.Resize(rect, new Rect(8, 9, 10, 11)) == new Rect(1, 2, 10, 11), "resize");
    Check(Board.Float(new FRect(1.5, 2, 3, 4), new FPoint(0.25, 0.5)) == new FRect(1.75, 2.5, 3, 4.5), "float");
    Check(Board.Tint(tint) == new Color(7, 8, 17, 0), "alpha");
    Check(Board.Tile(new Tile(true, 6, 2)) is { Lit: false, Row: 7, Column: 5 }, "tile");
}
CheckOriginal();
Console.WriteLine("External geometry hooks passed Lua, proceed, transparent color, getters and unload.");

void CheckOriginal()
{
    Check(board.Move(rect, point) == new Rect(11, 22, 3, 4), "original move");
    Check(Board.Resize(rect, default) == rect, "original resize");
    Check(Board.Tint(tint) == tint, "original tint");
}

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException($"External hook failed: {name}");
}

internal sealed class Board
{
    [ModHook("move")]
    public Rect Move(Rect r, Point p) => new(r.X + p.X, r.Y + p.Y, r.Width, r.Height);

    [ModHook("resize")]
    public static Rect Resize(Rect a, Rect b) => a;

    [ModHook("float")]
    public static FRect Float(FRect r, FPoint p) => new(r.X + p.X, r.Y + p.Y, r.Width, r.Height);

    [ModHook("tint")]
    public static Color Tint(Color c) => c;

    [ModHook("tile")]
    public static Tile Tile(Tile t) => new(t.Lit, t.Row + 1, t.Column);
}
