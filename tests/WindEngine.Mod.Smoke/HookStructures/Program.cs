using VertexGame;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

var assembly = typeof(Board).Assembly;
var board = new Board();
var position = new Vertex(2.5f, 4.25, true, 7, 12);
Check(board.Move(position, 2), 4.5f, 5.25, false, 8, 13);

using var lua = new ModSession(assembly);
using var js = new ModSession(assembly);
using var dll = new ModSession(assembly);
var luaBackend = new LuaModBackend();
var jsBackend = new JavaScriptModBackend();
var dllBackend = new DotNetModBackend();

lua.Reload(luaBackend, ModPackage.FromText("move.lua", """
    hook('board.move', function(v, speed)
      if v.X ~= 2.5 or v.Tile ~= 7 or speed ~= 2 then error('Lua input') end
      v.X = 999
      local r = proceed()
      return { X = r.X + 3, Y = r.Y + v.Y, Lit = r.Lit, Tile = r.Tile + 2, Serial = r.Serial + 10 }
    end)
    """));
js.Reload(jsBackend, ModPackage.FromText("move.js", """
    hook('board.move', (v, speed) => {
      if (v.X !== 2.5 || v.Y !== 4.25 || v.Tile !== 7 || speed !== 2) throw new Error('JS input');
      v.Y = 999;
      const r = proceed();
      return { X: r.X * 2, Y: r.Y + 2, Lit: !r.Lit, Tile: r.Tile + v.Tile, Serial: r.Serial + 100 };
    });
    """));
dll.Reload(dllBackend, GuestPackage(args[0]));
Check(board.Move(position, 2), 17.5f, 14, true, 18, 1123);

dll.Reload(dllBackend, GuestPackage(args[1]));
Check(board.Move(position, 2), 17.5f, 14, true, 18, 2123);
Throws(() => dll.Reload(dllBackend, GuestPackage(args[2])), "requires the published field layout");
Check(board.Move(position, 2), 17.5f, 14, true, 18, 2123);
Throws(() => board.Move(new Vertex(2.5f, 4.25, true, 7, 1L << 53), 2), "exceeds the exact Lua/JavaScript number range");

using var outer = new ModSession(assembly);
outer.Reload(jsBackend, ModPackage.FromText("outer.js", """
    hook('board.move', () => {
      const r = proceed();
      r.Y += 0.5;
      return r;
    });
    """));
Check(board.Move(position, 2), 17.5f, 14.5, true, 18, 2123);

outer.Reload(jsBackend, ModPackage.FromText("accessor.js", """
    hook('board.move', () => ({ get X() { throw new Error('getter executed'); }, Y: 0, Lit: false, Tile: 0, Serial: 0 }));
    """));
Throws(() => board.Move(position, 2), "requires own data field 'X'");

outer.Reload(luaBackend, ModPackage.FromText("malformed.lua", """
    hook('board.move', function()
      local r = { X = 2, Y = 0, Lit = false, Tile = 1, Serial = 0 }
      r.X = r
      return r
    end)
    """));
Throws(() => board.Move(position, 2), "Unsupported Lua value Table");

outer.Reload(luaBackend, ModPackage.FromText("fractional.lua", """
    hook('board.move', function() return { X = 2, Y = 0, Lit = false, Tile = 1.5, Serial = 0 } end)
    """));
Throws(() => board.Move(position, 2), "must return a value representable as UInt16");

if (board.Moves != 5 || position.X != 2.5f || position.Y != 4.25)
{
    throw new InvalidOperationException("A hook unexpectedly mutated or skipped the original gameplay.");
}

Console.WriteLine("Woven structure hooks passed Lua, JavaScript and managed callbacks, Proceed, reload and invalid results.");

static ModPackage GuestPackage(string path) => new("Guest.dll", new Dictionary<string, byte[]> { ["Guest.dll"] = File.ReadAllBytes(path) });

static void Check(Vertex actual, float x, double y, bool lit, ushort tile, long serial)
{
    if (actual.X != x || actual.Y != y || actual.Lit != lit || actual.Tile != tile || actual.Serial != serial)
    {
        throw new InvalidOperationException($"Expected ({x}, {y}, {lit}, {tile}, {serial}), got " +
            $"({actual.X}, {actual.Y}, {actual.Lit}, {actual.Tile}, {actual.Serial}).");
    }
}

static void Throws(Action run, string message)
{
    try { run(); }
    catch (Exception ex) when (ex.ToString().Contains(message, StringComparison.Ordinal)) { return; }
    throw new InvalidOperationException($"Expected a diagnostic containing '{message}'.");
}
