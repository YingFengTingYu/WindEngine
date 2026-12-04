using WindEngine.Mod;

public static class Guest
{
    [ModCallback("linked")]
    public static int Linked()
    {
        var list = new LinkedList<int>();
        list.AddLast(8);
        list.AddFirst(4);
        list.AddAfter(list.First!, 3);
        list.RemoveLast();
        int result = list.Count;
        foreach (int item in list) result = result * 10 + item;
        return result;
    }

    [ModCallback("sorted")]
    public static int Sorted()
    {
        var list = new SortedList<string, int>(4);
        list.Add("c", 2);
        list["a"] = 1;
        list["b"] = 3;
        list.Remove("c");
        int result = list.Count;
        foreach (var item in list) result = result * 10 + item.Value;
        return result;
    }

    [ModCallback("linked-reflect")]
    public static int LinkedReflection()
    {
        var type = typeof(LinkedList<>).MakeGenericType(typeof(int));
        var add = type.GetMethod("AddLast", [typeof(int)])!;
        var body = add.GetMethodBody();
        if (type != typeof(LinkedList<int>) || body?.GetILAsByteArray()?.Length is null or 0) return -1;
        var list = (LinkedList<int>)type.GetConstructor(Type.EmptyTypes)!.Invoke(null);
        add.Invoke(list, [7]);
        return list.Count * 10 + list.First!.Value;
    }

    [ModCallback("sorted-reflect")]
    public static int SortedReflection()
    {
        var type = typeof(SortedList<,>).MakeGenericType(typeof(string), typeof(int));
        var add = type.GetMethod("Add", [typeof(string), typeof(int)])!;
        var list = (SortedList<string, int>)type.GetConstructor([typeof(int)])!.Invoke([4]);
        add.Invoke(list, ["z", 30]);
        add.Invoke(list, ["a", 4]);
        return list.Count * 100 + list["a"] * 10 + list["z"];
    }

    [ModCallback("linked-activate")]
    public static int LinkedActivate()
    {
        var type = typeof(LinkedList<>).MakeGenericType(typeof(int));
        var list = (LinkedList<int>)Activator.CreateInstance(type)!;
        list.AddLast(2);
        return list.Count * 10 + list.First!.Value;
    }

    [ModCallback("sorted-activate")]
    public static int SortedActivate()
    {
        var type = typeof(SortedList<,>).MakeGenericType(typeof(string), typeof(int));
        var list = (SortedList<string, int>)Activator.CreateInstance(type)!;
        list.Add("a", 3);
        return list.Count * 10 + list["a"];
    }

    [ModCallback("linked-activate-args")]
    public static int LinkedActivateArguments()
    {
        var list = (LinkedList<int>)Activator.CreateInstance(typeof(LinkedList<int>), new object?[] { new[] { 4, 7 } })!;
        var node = (LinkedListNode<int>)Activator.CreateInstance(typeof(LinkedListNode<int>), new object?[] { 9 })!;
        list.AddLast(node);
        return list.Count * 100 + list.First!.Value * 10 + node.Value;
    }

    [ModCallback("sorted-activate-args")]
    public static int SortedActivateArguments()
    {
        var list = (SortedList<string, int>)Activator.CreateInstance(typeof(SortedList<string, int>), new object?[] { 8 })!;
        list.Add("a", 3);
        return list.Capacity * 100 + list.Count * 10 + list["a"];
    }

    [ModCallback("body")]
    public static int HasBody() =>
        typeof(LinkedList<int>).GetMethod("AddLast", [typeof(int)])!.GetMethodBody() == null ? 0 : 1;

    [ModCallback("array-search")]
    public static int ArraySearch()
    {
        int[] values = [11, 7, 5, 2, 1];
        var order = new Descending();
        int found = Array.BinarySearch(values, 1, 3, 5, order);
        int insertion = ~Array.BinarySearch(values, 1, 3, 6, order);
        int empty = ~Array.BinarySearch(values, 2, 0, 6, order);
        int rejected = 0;
        try { Array.BinarySearch(values, -1, 0, 6, order); }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "index") { rejected++; }
        try { Array.BinarySearch(values, 3, 3, 6, order); }
        catch (ArgumentException) { rejected++; }
        return found * 1000 + insertion * 100 + empty * 10 + rejected;
    }

    private sealed class Descending : IComparer<int>
    {
        public int Compare(int left, int right) => right.CompareTo(left);
    }
}
