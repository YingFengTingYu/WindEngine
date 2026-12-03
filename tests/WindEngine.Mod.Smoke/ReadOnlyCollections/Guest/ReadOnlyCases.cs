using System.Collections;
using System.Collections.ObjectModel;
using WindEngine.Mod;

public static class ReadOnlyCases
{
    [ModCallback("collection.readonly")]
    public static string Run(int mode) => mode switch
    {
        0 => ListView(),
        1 => ArrayView(),
        2 => Interfaces(),
        3 => GuestList(),
        4 => Empty(),
        5 => InvalidCopyDestinations(),
        6 => DerivedView(),
        7 => CollectionExpression(),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static string ListView()
    {
        var source = new List<int> { 4, 7 };
        var view = source.AsReadOnly();
        var other = source.AsReadOnly();
        Check(!ReferenceEquals(view, other) && !view.Equals(other) && !Equals(view, other));
        var cursor = view.GetEnumerator();
        var initial = cursor.Current;
        Check(cursor.MoveNext());
        int first = cursor.Current;
        source[0] = 20;
        Check(cursor.Current == first);
        string move = Fails(() => cursor.MoveNext());
        string reset = Fails(() => cursor.Reset());
        source.Add(30);
        source.RemoveAt(1);
        var alias = new ReadOnlyCollection<int>(view);
        var fresh = alias.GetEnumerator();
        Check(fresh.MoveNext() && fresh.Current == 20);
        fresh.Reset();
        Check(fresh.MoveNext() && fresh.Current == 20 && fresh.MoveNext() && fresh.Current == 30 && !fresh.MoveNext());
        Check(view.Sum() == 50 && view.Contains(30) && view.IndexOf(30) == 1);
        var legacy = ((IList)view).GetEnumerator();
        Check(Fails(() => ((IList)view).Clear()) == "NotSupportedException" && legacy.MoveNext());
        Check(Fails(() => ((ICollection<int>)view).Clear()) == "NotSupportedException" && legacy.MoveNext());
        string observation = initial + ":" + move + ":" + reset + ":" + view.Count + ":" + view[0] + ":" + view[1] + ":" + fresh.Current;
        source.Clear();
        Check(view.Count == 0 && other.Count == 0);
        return observation + ":" + Fails(() => legacy.MoveNext()) + ":" + Fails(() => fresh.MoveNext());
    }

    private static string ArrayView()
    {
        var first = new Key(4);
        var replacement = new Key(7);
        Key[] source = [first, new Key(2)];
        var view = Array.AsReadOnly(source);
        Check(!view.Equals(Array.AsReadOnly(source)));
        var cursor = view.GetEnumerator();
        string initial = Fails(() => _ = cursor.Current);
        Check(cursor.MoveNext() && ReferenceEquals(cursor.Current, first));
        source[0] = replacement;
        Check(ReferenceEquals(cursor.Current, replacement) && ReferenceEquals(view[0], replacement));
        bool containsEqual = view.Contains(new Key(7));
        int indexOfEqual = view.IndexOf(new Key(2));
        Check(view.Contains(replacement) && view.IndexOf(source[1]) == 1);
        var copy = new Key[3];
        view.CopyTo(copy, 1);
        Check(ReferenceEquals(copy[1], replacement) && ReferenceEquals(copy[2], source[1]));
        Check(ReferenceEquals(((ICollection)view).SyncRoot, ((ICollection)source).SyncRoot));
        Check(ReferenceEquals(view.ToArray()[0], replacement));
        IReadOnlyList<object> covariant = view;
        Check(ReferenceEquals(covariant[0], replacement) && covariant.Count == 2);
        var counters = new[] { new Counter { Value = 5 } };
        var structView = Array.AsReadOnly(counters);
        var value = structView[0];
        value.Value++;
        Check(structView[0].Value == 5);
        return initial + ":" + view.Count + ":" + ((IEnumerable)view).GetEnumerator().MoveNext() + ":" + value.Value + ":" + containsEqual + ":" + indexOfEqual;
    }

    private static string Interfaces()
    {
        var view = new List<int> { 1, 2 }.AsReadOnly();
        IList<int> list = view;
        IList legacy = view;
        ICollection untyped = view;
        Check(list.IsReadOnly && legacy.IsReadOnly && legacy.IsFixedSize && !untyped.IsSynchronized);
        Check(list.Count == 2 && legacy.Count == 2 && (int)legacy[1]! == 2);
        Check(legacy.Contains(1) && !legacy.Contains("1") && !legacy.Contains(null) && legacy.IndexOf("1") == -1);
        Check(ReferenceEquals(untyped.SyncRoot, untyped.SyncRoot));
        Check(Fails(() => list[0] = 5) == "NotSupportedException");
        Check(Fails(() => list.Add(5)) == "NotSupportedException");
        Check(Fails(() => list.Insert(0, 5)) == "NotSupportedException");
        Check(Fails(() => list.Remove(5)) == "NotSupportedException");
        Check(Fails(() => list.RemoveAt(0)) == "NotSupportedException");
        Check(Fails(() => list.Clear()) == "NotSupportedException");
        Check(Fails(() => legacy[0] = "bad") == "NotSupportedException");
        Check(Fails(() => legacy.Add("bad")) == "NotSupportedException");
        Check(Fails(() => legacy.Insert(0, "bad")) == "NotSupportedException");
        Check(Fails(() => legacy.Remove("bad")) == "NotSupportedException");
        Check(Fails(() => legacy.RemoveAt(0)) == "NotSupportedException");
        Check(Fails(() => legacy.Clear()) == "NotSupportedException");
        var boxed = new object[2];
        untyped.CopyTo(boxed, 0);
        Check((int)boxed[0] == 1 && (int)boxed[1] == 2);
        var nullable = (IList)Array.AsReadOnly(new int?[] { null, 4 });
        Check(nullable.Contains(null) && nullable.Contains(4) && nullable.IndexOf(4) == 1);
        var enumView = (IList)Array.AsReadOnly(new DayOfWeek[] { DayOfWeek.Monday });
        Check((DayOfWeek)enumView[0]! == DayOfWeek.Monday && enumView.Contains(DayOfWeek.Monday));
        var cursor = legacy.GetEnumerator();
        string initial = Fails(() => _ = cursor.Current);
        Check(cursor.MoveNext() && (int)cursor.Current == 1);
        return initial + ":" + Fails(() => _ = legacy[-1]) + ":" + view[0];
    }

    private static string GuestList()
    {
        var source = new CustomList();
        var view = new ReadOnlyCollection<int>(source);
        Check(view[0] == 10 && view.Contains(100) && view.IndexOf(100) == 1);
        source.Source[0] = 20;
        Check(view[0] == 20);
        var copy = new[] { 0, 0 };
        view.CopyTo(copy, 0);
        Check(copy[0] == 1000 && copy[1] == 2000);
        bool sameRoot = ReferenceEquals(((ICollection)view).SyncRoot, source);
        var generic = view.GetEnumerator();
        var untyped = ((IEnumerable)view).GetEnumerator();
        Check(generic.MoveNext() && untyped.MoveNext());
        Check(generic.Current == 20);
        return view.Count + ":" + ((IList)view).IndexOf(100) + ":" + view.Sum() + ":" + sameRoot + ":" + (int)untyped.Current;
    }

    private static string Empty()
    {
        var source = new List<int>();
        var view = source.AsReadOnly();
        var generic = view.GetEnumerator();
        var untyped = ((IEnumerable)view).GetEnumerator();
        source.Add(7);
        bool same = ReferenceEquals(Array.AsReadOnly(Array.Empty<int>()), ReadOnlyCollection<int>.Empty);
        bool sameList = ReferenceEquals(new List<int>().AsReadOnly(), ReadOnlyCollection<int>.Empty);
        var missing = Fails(() => _ = new ReadOnlyCollection<int>(null!));
        var missingArray = Fails(() => _ = Array.AsReadOnly<int>(null!));
        return same + ":" + sameList + ":" + Fails(() => generic.MoveNext()) + ":" + Fails(() => untyped.MoveNext()) + ":" + missing + ":" + missingArray;
    }

    private static string InvalidCopyDestinations()
    {
        var view = new List<int> { 1, 2 }.AsReadOnly();
        var arrayView = Array.AsReadOnly(new[] { 1, 2 });
        ICollection untyped = view;
        ICollection array = arrayView;
        return Fails(() => view.CopyTo(null!, 0)) + ":" + Fails(() => view.CopyTo(new int[1], 0)) + ":" +
            Fails(() => untyped.CopyTo(new string[2], 0)) + ":" + Fails(() => untyped.CopyTo(new long[2], 0)) + ":" +
            Fails(() => untyped.CopyTo(new int[2, 2], 0)) + ":" + Fails(() => arrayView.CopyTo(new int[2], -1)) + ":" +
            Fails(() => array.CopyTo(new string[2], 0)) + ":" + Fails(() => array.CopyTo(new long[2], 0));
    }

    private static string DerivedView()
    {
        var backing = new List<int> { 10 };
        var view = new Derived(backing);
        Check(ReferenceEquals(view.Backing, backing));
        return view.Count + ":" + view[0];
    }

    private static string CollectionExpression()
    {
        ReadOnlyCollection<int> view = [2, 4, 8];
        var item = new Key(20);
        Key[] array = [item];
        var snapshot = ReadOnlyCollection.CreateCollection<Key>(array);
        array[0] = new Key(30);
        Check(ReferenceEquals(snapshot[0], item));
        ReadOnlyCollection<int> empty = [];
        return view.Sum() + ":" + snapshot.Count + ":" + ReferenceEquals(empty, ReadOnlyCollection<int>.Empty);
    }

    private static void Check(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Read-only collection assertion failed.");
        }
    }

    private static string Fails(Action operation)
    {
        try
        {
            operation();
            return "ok";
        }
        catch (Exception error)
        {
            return error.GetType().Name;
        }
    }

    private sealed class Key(int value) : IEquatable<Key>
    {
        public bool Equals(Key? other) => other is not null && value == other.Value;
        private int Value => value;
    }

    private struct Counter
    {
        public int Value;
    }

    private sealed class Derived(IList<int> list) : ReadOnlyCollection<int>(list)
    {
        public IList<int> Backing => Items;
    }

    private sealed class CustomList : IList<int>
    {
        public readonly List<int> Source = new() { 10, 11 };
        int ICollection<int>.Count => Source.Count;
        int IList<int>.this[int index] { get => Source[index]; set => Source[index] = value; }
        bool ICollection<int>.Contains(int item) => item == 100;
        int IList<int>.IndexOf(int item) => item == 100 ? 1 : -1;
        void ICollection<int>.CopyTo(int[] array, int index)
        {
            array[index] = 1000;
            array[index + 1] = 2000;
        }
        IEnumerator<int> IEnumerable<int>.GetEnumerator() => ((IEnumerable<int>)Source).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable)new[] { 999 }).GetEnumerator();
        bool ICollection<int>.IsReadOnly => false;
        void ICollection<int>.Add(int item) => Source.Add(item);
        void ICollection<int>.Clear() => Source.Clear();
        bool ICollection<int>.Remove(int item) => Source.Remove(item);
        void IList<int>.Insert(int index, int item) => Source.Insert(index, item);
        void IList<int>.RemoveAt(int index) => Source.RemoveAt(index);
    }
}
