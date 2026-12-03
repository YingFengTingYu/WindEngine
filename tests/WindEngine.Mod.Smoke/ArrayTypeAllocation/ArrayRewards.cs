using System;

public static class ArrayRewards
{
    private struct Reward<T>
    {
        public T Points;
    }

    public static void Main(string[] args) => typeof(ArrayRewards).GetMethod(args[0])!.Invoke(null, null);

    public static void Vector()
    {
        var rewards = (Reward<int>[])Array.CreateInstanceFromArrayType(typeof(Reward<int>[]), 2);
        ref var first = ref rewards[0];
        first.Points = 17;
        Console.WriteLine($"result={rewards.Rank},{rewards.Length},{rewards[0].Points},{rewards[1].Points}");
    }

    public static void Jagged()
    {
        var rewards = (int[][])Array.CreateInstanceFromArrayType(typeof(int[][]), new[] { 2 });
        rewards[0] = new[] { 31 };
        Console.WriteLine($"result={rewards.GetType() == typeof(int[][])},{rewards[0][0]},{rewards[1] == null}");
    }

    public static void Matrix()
    {
        var rewards = (int[,])Array.CreateInstanceFromArrayType(typeof(int[,]), 2, 3);
        rewards[1, 2] = 23;
        Console.WriteLine($"result={rewards.Rank},{rewards.GetLength(0)},{rewards.GetLength(1)},{rewards[1, 2]}");
    }

    public static void ShiftedMatrix()
    {
        int[] lengths = [2, 3];
        int[] lowerBounds = [-2, 4];
        var rewards = (int[,])Array.CreateInstanceFromArrayType(typeof(int[,]), lengths, lowerBounds);
        rewards[-1, 6] = 29;
        lengths[1] = 1;
        lowerBounds[0] = 0;
        Console.WriteLine($"result={rewards.GetLowerBound(0)},{rewards.GetUpperBound(1)},{rewards.Length},{rewards[-1, 6]}");
    }

    public static void EmptyVector()
    {
        var rewards = Array.CreateInstanceFromArrayType(typeof(int[]), new[] { 0 }, new[] { 0 });
        Console.WriteLine($"result={rewards.GetType() == typeof(int[])},{rewards.Length},{rewards.GetUpperBound(0)}");
    }

    public static void ShiftedRankOne()
    {
        var type = typeof(int).MakeArrayType(1);
        var rewards = Array.CreateInstanceFromArrayType(type, new[] { 3 }, new[] { -4 });
        rewards.SetValue(37, -2);
        Console.WriteLine($"result={rewards.GetType() == type},{rewards.GetLowerBound(0)},{rewards.GetUpperBound(0)},{rewards.GetValue(-2)}");
    }

    public static void ZeroBoundRankOne()
    {
        var type = typeof(int).MakeArrayType(1);
        var rewards = Array.CreateInstanceFromArrayType(type, 3);
        rewards.SetValue(41, 2);
        Console.WriteLine($"result={rewards.GetType() == typeof(int[])},{rewards.GetLowerBound(0)},{rewards.GetValue(2)}");
    }

    public static void OpenElement()
    {
        try
        {
            Array.CreateInstanceFromArrayType(typeof(Reward<>).MakeArrayType(), 1);
            Console.WriteLine("result=accepted");
        }
        catch (NotSupportedException)
        {
            Console.WriteLine("result=NotSupportedException");
        }
    }

    public static void Validation()
    {
        Observe(() => Array.CreateInstanceFromArrayType(null!, 1));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int[]), (int[])null!));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int[,]), new[] { 1, 2 }, null!));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int), -1));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int), 1));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int[,]), 1));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int[,]), new[] { -1 }));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int[,]), new[] { 1, 2 }, new[] { 0 }));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int[]), new[] { -1 }, new[] { 1 }));
        Observe(() => Array.CreateInstanceFromArrayType(typeof(int[,]), new[] { 0, -1 }));
    }

    private static void Observe(Func<Array> create)
    {
        try
        {
            create();
            Console.WriteLine("result=accepted");
        }
        catch (ArgumentException error)
        {
            Console.WriteLine($"result={error.GetType().Name}:{error.ParamName}");
        }
    }
}
