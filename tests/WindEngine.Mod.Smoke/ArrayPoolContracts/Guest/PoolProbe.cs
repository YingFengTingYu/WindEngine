using System;
using System.Buffers;

public static class PoolProbe
{
    private struct Score
    {
        public int Amount;
        public string? Player;
    }

    public static void Main(string[] args) => typeof(PoolProbe).GetMethod(args[0])!.Invoke(null, null);

    public static void LengthsAndIdentity()
    {
        var pool = ArrayPool<int>.Shared;
        var empty = pool.Rent(0);
        Console.WriteLine(empty.Length);
        Console.WriteLine(ReferenceEquals(empty, pool.Rent(0)));
        Console.WriteLine(ReferenceEquals(pool, ArrayPool<int>.Shared));
        Console.WriteLine(!ReferenceEquals(pool, ArrayPool<uint>.Shared));
        Console.WriteLine(typeof(ArrayPool<int>).IsAssignableFrom(pool.GetType()));
        Console.WriteLine(pool.GetType().Name);
        foreach (int length in new int[] { 1, 16, 17, 64, 65 })
        {
            var array = pool.Rent(length);
            Console.WriteLine(array.Length);
            pool.Return(array);
        }
        pool.Return(empty, clearArray: true);
    }

    public static void ReferenceClearing()
    {
        var pool = ArrayPool<string>.Shared;
        var array = pool.Rent(2);
        Console.WriteLine(array[0] == null);
        array[0] = "retained";
        array[^1] = "tail";
        pool.Return(array);
        array = pool.Rent(2);
        Console.WriteLine(array[0]);
        Console.WriteLine(array[^1]);
        pool.Return(array, clearArray: true);
        array = pool.Rent(2);
        Console.WriteLine(array[0] == null && array[^1] == null);
        pool.Return(array);
    }

    public static void GenericValues()
    {
        var pool = Shared<Score>();
        var scores = pool.Rent(17);
        scores[0].Amount = 314;
        scores[0].Player = "one";
        scores[^1].Amount = 159;
        pool.Return(scores);
        scores = pool.Rent(17);
        Console.WriteLine(scores.Length);
        Console.WriteLine(scores[0].Amount);
        Console.WriteLine(scores[0].Player);
        Console.WriteLine(scores[^1].Amount);
        pool.Return(scores, clearArray: true);
        scores = pool.Rent(17);
        Console.WriteLine(scores[0].Amount == 0 && scores[0].Player == null && scores[^1].Amount == 0);
        pool.Return(scores);

        var nativePool = Shared<nuint>();
        var native = nativePool.Rent(2);
        native[0] = (nuint)31;
        nativePool.Return(native);
        native = nativePool.Rent(2);
        Console.WriteLine((ulong)native[0]);
        nativePool.Return(native, clearArray: true);
        native = nativePool.Rent(2);
        Console.WriteLine(native[0] == 0);
        nativePool.Return(native);
    }

    public static void InvalidArguments()
    {
        var pool = ArrayPool<byte>.Shared;
        try { _ = pool.Rent(-5); }
        catch (ArgumentOutOfRangeException error) { Console.WriteLine(error.ParamName); }
        try { pool.Return(null!); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
        byte[] ordinary = [12, 34, 56];
        try { pool.Return(ordinary, clearArray: true); }
        catch (ArgumentException error) { Console.WriteLine(error.ParamName); }
        Console.WriteLine(ordinary[0] == 0 && ordinary[1] == 0 && ordinary[2] == 0);
        var exact = new byte[16];
        exact[15] = 42;
        pool.Return(exact, clearArray: true);
        Console.WriteLine(exact[15] == 0);
    }

    public static void NearBudget()
    {
        var pool = ArrayPool<byte>.Shared;
        var array = pool.Rent(900_000);
        Console.WriteLine(array.Length >= 900_000);
        array[899_999] = 91;
        pool.Return(array, clearArray: true);
        Console.WriteLine(array[899_999] == 0);
    }

    public static void Isolation()
    {
        var pool = ArrayPool<string>.Shared;
        var array = pool.Rent(1);
        Console.WriteLine(array[0] ?? "empty");
        array[0] = "retained";
        pool.Return(array);
    }

    public static void OutsideBudget() => Console.WriteLine(ArrayPool<uint>.Shared.Rent(int.MaxValue).Length);

    private static ArrayPool<T> Shared<T>() => ArrayPool<T>.Shared;
}
