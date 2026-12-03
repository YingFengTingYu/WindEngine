using System.Collections;

public static class FrameworkArrayOperations
{
    private struct Medal { public int Points; }

    public static void Run()
    {
        IList tiles = new string[] { "gold", "silver", "gold" };
        Console.WriteLine("properties=" + tiles.IsReadOnly + "/" + tiles.IsFixedSize + "/" + tiles.IsSynchronized +
            "/" + ReferenceEquals(tiles.SyncRoot, tiles) + "/" + tiles.Count);
        Console.WriteLine("search=" + tiles.IndexOf("gold") + "/" + tiles.Contains("silver") + "/" + tiles.IndexOf(1));
        Console.WriteLine("invalid-set=" + Error(() => tiles[1] = 42) + "/" + tiles[1]);
        Console.WriteLine("fixed=" + Error(() => tiles.Add(null)) + "/" + Error(() => tiles.Remove("gold")));

        var shifted = (IList)Array.CreateInstance(typeof(int), [3], [-2]);
        shifted[-2] = (short)7;
        shifted[-1] = 9;
        Console.WriteLine("shifted=" + shifted[-2] + "/" + shifted.IndexOf(9) + "/" + shifted.IndexOf(12) +
            "/" + Error(() => { _ = shifted[1]; }));
        Array copy = Array.CreateInstance(typeof(int), [5], [3]);
        shifted.CopyTo(copy, 4);
        Console.WriteLine("copy=" + copy.GetValue(4) + "/" + copy.GetValue(5) + "/" + copy.GetValue(6));
        shifted.Clear();
        Console.WriteLine("clear=" + shifted[-2] + "/" + shifted[-1]);

        var medals = new[] { new Medal { Points = 3 } };
        IList boxed = medals;
        var earned = (Medal)boxed[0]!;
        earned.Points++;
        Console.WriteLine("boxed-read=" + medals[0].Points);
        boxed[0] = earned;
        Console.WriteLine("boxed-write=" + medals[0].Points);

        IList grid = new int[,] { { 1, 2 }, { 3, 4 } };
        var cursor = grid.GetEnumerator();
        string order = "";
        while (cursor.MoveNext()) order += cursor.Current;
        string after = Error(() => { _ = cursor.Current; });
        cursor.Reset();
        cursor.MoveNext();
        Console.WriteLine("enumeration=" + order + "/" + after + "/" + cursor.Current + "/" + (cursor is IDisposable));
        Console.WriteLine("rank=" + Error(() => { _ = grid[0]; }) + "/" + Error(() => grid.IndexOf(1)));
        grid.Clear();
        Console.WriteLine("grid-clear=" + ((int[,])grid)[1, 1]);
    }

    private static string Error(Action action)
    {
        try { action(); return "ok"; }
        catch (Exception error) { return error.GetType().Name; }
    }
}
