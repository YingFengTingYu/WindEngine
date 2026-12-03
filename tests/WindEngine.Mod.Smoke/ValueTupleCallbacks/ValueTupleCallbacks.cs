using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static class ValueTupleCallbacks
{
    private static object? observedBox;
    private static byte[]? observedBytes;
    private static bool throwAfterWrite;

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(TypedFormatting): TypedFormatting(); break;
            case nameof(TypedHashing): TypedHashing(); break;
            case nameof(CastFormatting): CastFormatting(); break;
            case nameof(CastHashing): CastHashing(); break;
            case nameof(RestHashing): RestHashing(); break;
            case nameof(RestInterfaceFormatting): RestInterfaceFormatting(); break;
            case nameof(StructuralEquality): StructuralEquality(); break;
            case nameof(StructuralOrdering): StructuralOrdering(); break;
            case nameof(StructuralThrow): StructuralThrow(); break;
            case nameof(FormattingWritesBeforeThrow): FormattingWritesBeforeThrow(); break;
            case nameof(HashWritesBeforeThrow): HashWritesBeforeThrow(); break;
            case nameof(CastWritesBeforeThrow): CastWritesBeforeThrow(); break;
            case nameof(BoxedItems): BoxedItems(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void BoxedItems()
    {
        object shared = new object();
        Inspect(((int)37, 3.75m, new DateTime(123L), (int?)7, shared));
        Inspect(Tuple.Create(37, 3.75m, new DateTime(123L), (int?)7, shared));
        var timestamp = new DateTime(77L);
        object first = timestamp, second = timestamp;
        Unsafe.Unbox<DateTime>(first) = new DateTime(88L);
        Console.WriteLine(((DateTime)second).Ticks);
        Console.WriteLine(timestamp.Ticks);
        int? empty = null;
        ITuple missing = (empty, (string?)null);
        Console.WriteLine((object?)empty == null && missing[0] == null && missing[1] == null);

        ITuple tasks = ValueTuple.Create(new System.Threading.Tasks.ValueTask<int>(31));
        var task = tasks[0]!;
        Console.WriteLine(ReferenceEquals(task, tasks[0]));
        Console.WriteLine(((System.Threading.Tasks.ValueTask<int>)task).Result);

        static void Inspect(ITuple tuple)
        {
            for (int i = 0; i < tuple.Length; i++)
                Console.WriteLine(ReferenceEquals(tuple[i], tuple[i]));
            object score = tuple[0]!;
            Unsafe.Unbox<int>(score) = 90;
            Console.WriteLine((int)score);
            Console.WriteLine((int)tuple[0]!);
        }
    }

    public static void TypedFormatting()
    {
        var pair = (new Item(10), new Item(20));
        Console.WriteLine(pair.ToString());
        ShowPair("pair", pair);
        var single = new ValueTuple<Item>(new Item(30));
        Console.WriteLine(single.ToString());
        Console.WriteLine("single " + single.Item1.Number);
    }

    public static void TypedHashing()
    {
        var pair = (new Item(10), new Item(20));
        Console.WriteLine(pair.GetHashCode() == HashCode.Combine(11, 21));
        ShowPair("pair", pair);
        var single = new ValueTuple<Item>(new Item(30));
        Console.WriteLine(single.GetHashCode());
        Console.WriteLine("single " + single.Item1.Number);
    }

    public static void CastFormatting()
    {
        var bytes = new byte[Unsafe.SizeOf<(Item, Item)>()];
        var view = MemoryMarshal.Cast<byte, (Item, Item)>(bytes.AsSpan());
        view[0] = (new Item(10), new Item(20));
        var copy = view[0];
        Console.WriteLine(copy.ToString());
        ShowPair("copy", copy);
        ShowPair("view after copy", view[0]);
        ref var alias = ref view[0];
        Console.WriteLine(alias.ToString());
        ShowPair("view after alias", view[0]);
    }

    public static void CastHashing()
    {
        var bytes = new byte[Unsafe.SizeOf<(Item, Item)>()];
        var view = MemoryMarshal.Cast<byte, (Item, Item)>(bytes.AsSpan());
        view[0] = (new Item(10), new Item(20));
        var copy = view[0];
        int expected = HashCode.Combine(11, 21);
        Console.WriteLine(copy.GetHashCode() == expected);
        ShowPair("copy", copy);
        ShowPair("view after copy", view[0]);
        ref var alias = ref view[0];
        Console.WriteLine(alias.GetHashCode() == expected);
        ShowPair("view after alias", view[0]);
    }

    public static void RestHashing()
    {
        var tuple = (new Item(1), new Item(2), 3, 4, 5, 6, 7, new Item(8), new Item(9));
        int expected = HashCode.Combine(3, 3, 4, 5, 6, 7, HashCode.Combine(9, 10));
        Console.WriteLine(tuple.GetHashCode() == expected);
        Console.WriteLine("prefix " + tuple.Item1.Number + " " + tuple.Item2.Number);
        ShowPair("rest", tuple.Rest);
    }

    public static void RestInterfaceFormatting()
    {
        IStructuralEquatable box = (new Item(1), 2, 3, 4, 5, 6, 7, new Item(8), new Item(9));
        Console.WriteLine(box.ToString());
        var tuple = ((Item, int, int, int, int, int, int, Item, Item))box;
        Console.WriteLine("prefix " + tuple.Item1.Number);
        ShowPair("rest", tuple.Rest);
    }

    public static void StructuralEquality()
    {
        var comparer = new EditingComparer();
        Console.WriteLine(((IStructuralEquatable)comparer.Left).Equals(comparer.Right, comparer));
        comparer.ShowBoxes();
    }

    public static void StructuralOrdering()
    {
        var comparer = new EditingComparer();
        Console.WriteLine(((IStructuralComparable)comparer.Left).CompareTo(comparer.Right, comparer));
        comparer.ShowBoxes();
    }

    public static void StructuralThrow()
    {
        var comparer = new EditingComparer { ThrowOnFirst = true };
        try
        {
            _ = ((IStructuralComparable)comparer.Left).CompareTo(comparer.Right, comparer);
            Console.WriteLine("returned");
        }
        catch (CallbackException)
        {
            Console.WriteLine("caught");
        }
        comparer.ShowBoxes();
    }

    public static void FormattingWritesBeforeThrow()
    {
        object box = new ValueTuple<Item>(new Item(10));
        observedBox = box;
        throwAfterWrite = true;
        try
        {
            _ = box.ToString();
            Console.WriteLine("returned");
        }
        catch (CallbackException)
        {
            Console.WriteLine("caught");
        }
        finally
        {
            observedBox = null;
            throwAfterWrite = false;
        }
        Console.WriteLine("after " + ((ValueTuple<Item>)box).Item1.Number);
    }

    public static void HashWritesBeforeThrow()
    {
        object box = new ValueTuple<Item>(new Item(10));
        observedBox = box;
        throwAfterWrite = true;
        try
        {
            _ = box.GetHashCode();
            Console.WriteLine("returned");
        }
        catch (CallbackException)
        {
            Console.WriteLine("caught");
        }
        finally
        {
            observedBox = null;
            throwAfterWrite = false;
        }
        Console.WriteLine("after " + ((ValueTuple<Item>)box).Item1.Number);
    }

    public static void CastWritesBeforeThrow()
    {
        var bytes = new byte[Unsafe.SizeOf<ValueTuple<Item>>()];
        var view = MemoryMarshal.Cast<byte, ValueTuple<Item>>(bytes.AsSpan());
        view[0] = new ValueTuple<Item>(new Item(10));
        observedBytes = bytes;
        throwAfterWrite = true;
        try
        {
            _ = view[0].GetHashCode();
            Console.WriteLine("returned");
        }
        catch (CallbackException)
        {
            Console.WriteLine("caught");
        }
        finally
        {
            observedBytes = null;
            throwAfterWrite = false;
        }
        Console.WriteLine("after " + view[0].Item1.Number);
    }

    private static void ShowPair(string label, (Item, Item) value)
    {
        Console.WriteLine(label + " " + value.Item1.Number + " " + value.Item2.Number);
    }

    private struct Item(int number)
    {
        public int Number = number;

        private int Next
        {
            get { return ++Number; }
        }

        public override string ToString() => Step("format").ToString();
        public override int GetHashCode() => Step("hash");

        private int Step(string operation)
        {
            int next = Next;
            Console.WriteLine(operation + " " + next);
            if (observedBox != null)
            {
                Console.WriteLine("during " + Unsafe.Unbox<ValueTuple<Item>>(observedBox).Item1.Number);
            }
            if (observedBytes != null)
            {
                var external = MemoryMarshal.Cast<byte, ValueTuple<Item>>(observedBytes.AsSpan());
                Console.WriteLine("during " + external[0].Item1.Number);
            }
            if (throwAfterWrite)
            {
                throw new CallbackException();
            }
            return next;
        }
    }

    private sealed class EditingComparer : IEqualityComparer, IComparer
    {
        public readonly object Left = (3, 4);
        public readonly object Right = (3, 4);
        public bool ThrowOnFirst;
        private int calls;

        bool IEqualityComparer.Equals(object? left, object? right) => Compare(left, right) == 0;
        int IEqualityComparer.GetHashCode(object value) => (int)value;

        public int Compare(object? left, object? right)
        {
            int x = (int)left!;
            int y = (int)right!;
            Console.WriteLine("compare " + x + "/" + y);
            if (calls++ == 0)
            {
                Unsafe.Unbox<(int, int)>(Left).Item2 = 44;
                Unsafe.Unbox<(int, int)>(Right).Item2 = 99;
                ShowBoxes();
                if (ThrowOnFirst) { throw new CallbackException(); }
            }
            return x - y;
        }

        public void ShowBoxes()
        {
            Console.WriteLine("boxes " + ((ValueTuple<int, int>)Left).Item2 + " " + ((ValueTuple<int, int>)Right).Item2);
        }
    }

    private sealed class CallbackException : Exception;
}
