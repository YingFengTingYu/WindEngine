using System.Collections;
using System.Reflection;

public static class LinkedListCases
{
    public static void Main(string[] args) => typeof(LinkedListCases).GetMethod(args[0])!.Invoke(null, null);

    public static void Gameplay()
    {
        var rounds = new LinkedList<int>();
        var blue = rounds.AddLast(11);
        var gold = rounds.AddLast(20);
        rounds.AddFirst(7);
        rounds.AddAfter(blue, 13);
        rounds.AddBefore(gold, 17);
        Show("rounds", Sequence(rounds));
        rounds.RemoveFirst();
        rounds.RemoveLast();
        Show("cancel", rounds.Remove(13));
        Show("cancel missing", rounds.Remove(13));
        Show("same blue", ReferenceEquals(rounds.First, blue));
        int score = 0;
        while (rounds.First is { } award)
        {
            score += award.Value;
            rounds.Remove(award);
        }
        Show("score", score);
        Show("empty", rounds.Count == 0 && rounds.First == null && rounds.Last == null);
    }

    public static void NodeIdentity()
    {
        var list = new LinkedList<string?>(new string?[] { "rune", null, "rune" });
        var first = list.First!;
        var last = list.Last!;
        Show("endpoints", first.Previous == null && last.Next == null && ReferenceEquals(first.List, list));
        Show("duplicates", ReferenceEquals(list.Find("rune"), first) && ReferenceEquals(list.FindLast("rune"), last));
        Show("null", list.Contains(null) && ReferenceEquals(list.Find(null), first.Next) && ReferenceEquals(list.FindLast(null), first.Next));
        Show("missing", list.Find("missing") == null && list.FindLast("missing") == null);

        var marker = new LinkedListNode<string?>("map");
        Show("new detached", Detached(marker));
        list.AddBefore(first, marker);
        Show("before", ReferenceEquals(list.First, marker) && ReferenceEquals(first.Previous, marker));
        list.Remove(marker);
        Show("removed", Detached(marker) && marker.Value == "map");
        list.AddAfter(last, marker);
        Show("after", ReferenceEquals(last.Next, marker) && ReferenceEquals(list.Last, marker));
        list.RemoveLast();
        var destination = new LinkedList<string?>();
        destination.AddFirst(marker);
        var carry = new LinkedListNode<string?>("carry");
        destination.AddLast(carry);
        Show("moved", ReferenceEquals(marker.List, destination) && ReferenceEquals(carry.Previous, marker));
        Show("remove first match", list.Remove("rune") && Detached(first) && ReferenceEquals(list.Find("rune"), last));
        var center = list.First!;
        list.Clear();
        destination.Clear();
        Show("clear detaches", Detached(center) && Detached(last) && Detached(carry) && Detached(marker));
        Show("values survive", first.Value == "rune" && last.Value == "rune" && carry.Value == "carry" && marker.Value == "map");
    }

    public static void Validation()
    {
        var first = new LinkedList<int>();
        var second = new LinkedList<int>();
        var foreign = second.AddLast(9);
        var local = first.AddLast(7);
        var unattached = new LinkedListNode<int>(5);
        Error("null collection", () => _ = new LinkedList<int>(null!));
        Error("null first", () => first.AddFirst((LinkedListNode<int>)null!));
        Error("null last", () => first.AddLast((LinkedListNode<int>)null!));
        Error("null anchor", () => first.AddAfter(null!, 5));
        Error("null new node", () => first.AddBefore(local, (LinkedListNode<int>)null!));
        Error("foreign anchor", () => first.AddBefore(foreign, 5));
        Error("detached anchor", () => first.AddAfter(unattached, 5));
        Error("same list node", () => first.AddAfter(local, local));
        Error("foreign attached node", () => first.AddFirst(foreign));
        Error("null remove", () => first.Remove((LinkedListNode<int>)null!));
        Error("foreign remove", () => first.Remove(foreign));
        Error("detached remove", () => first.Remove(unattached));
        Show("failed edits preserve list", first.Count == 1 && ReferenceEquals(first.First, local) && second.Count == 1 && Detached(unattached));
        first.Clear();
        Error("remove first empty", () => first.RemoveFirst());
        Error("remove last empty", () => first.RemoveLast());
    }

    public static void ValueAliases()
    {
        var list = new LinkedList<Reward>();
        var gold = list.AddLast(new Reward { Coins = 12, Wins = 1 });
        var silver = list.AddLast(new Reward { Coins = 5, Wins = 2 });
        var copy = gold.Value;
        copy.Coins += 100;
        Show("value copy", gold.Value.Coins);
        var enumerator = list.GetEnumerator();
        enumerator.MoveNext();

        ref Reward alias = ref gold.ValueRef;
        ref int coins = ref gold.ValueRef.Coins;
        alias.Wins++;
        coins += 3;
        Show("alias write", gold.Value.Coins);
        Show("alias member", gold.Value.Wins);
        Show("other node", silver.Value.Coins);
        Show("enumerator captures a struct copy", enumerator.Current.Coins == 12 && enumerator.Current.Wins == 1);
        gold.Value = new Reward { Coins = 30, Wins = 8 };
        Show("property write via retained aliases", alias.Coins == 30 && alias.Wins == 8 && coins == 30);

        list.Remove(gold);
        Show("detached alias", Detached(gold));
        var other = new LinkedList<Reward>();
        other.AddFirst(gold);
        alias.Coins += copy.Coins;
        Show("moved alias", other.First!.Value.Coins);
        other.Clear();
        coins++;
        Show("clear alias", gold.Value.Coins);

        var scalar = new LinkedListNode<int>(20);
        Add(ref scalar.ValueRef, 2);
        Show("scalar byref", scalar.Value);
    }

    public static void EnumeratorBounds()
    {
        var list = new LinkedList<int>(new[] { 17, 23 });
        var direct = list.GetEnumerator();
        Show("concrete before", direct.Current);
        Show("concrete next", direct.MoveNext());
        var clone = direct;
        Show("concrete value", direct.Current);
        direct.MoveNext();
        Show("copy independent", clone.Current);
        Show("concrete second", direct.Current);
        Show("concrete end", direct.MoveNext());
        Show("concrete after", direct.Current);

        IEnumerator boxedCopy = clone;
        boxedCopy.Reset();
        Error("reset boxed current", () => _ = boxedCopy.Current);
        Show("unboxed unchanged", clone.Current);
        boxedCopy.MoveNext();
        Show("boxed restart", boxedCopy.Current);

        using IEnumerator<int> generic = ((IEnumerable<int>)list).GetEnumerator();
        IEnumerator nongeneric = ((IEnumerable)list).GetEnumerator();
        Show("generic before", generic.Current);
        Error("nongeneric before", () => _ = nongeneric.Current);
        generic.MoveNext();
        nongeneric.MoveNext();
        Show("generic first", generic.Current);
        Show("nongeneric first", nongeneric.Current);
        generic.Reset();
        nongeneric.Reset();
        Show("generic reset", generic.Current);
        Error("nongeneric reset", () => _ = nongeneric.Current);
        while (generic.MoveNext()) { }
        while (nongeneric.MoveNext()) { }
        Show("generic after", generic.Current);
        Error("nongeneric after", () => _ = nongeneric.Current);
        Show("nongeneric repeated end", nongeneric.MoveNext());

        var empty = new LinkedList<int>();
        var emptyDirect = empty.GetEnumerator();
        using IEnumerator<int> emptyGeneric = ((IEnumerable<int>)empty).GetEnumerator();
        IEnumerator emptyUntyped = ((IEnumerable)empty).GetEnumerator();
        Show("empty concrete", emptyDirect.MoveNext());
        Show("empty generic", emptyGeneric.MoveNext());
        Error("empty nongeneric before", () => _ = emptyUntyped.Current);
        Show("empty nongeneric", emptyUntyped.MoveNext());
        Error("empty nongeneric after", () => _ = emptyUntyped.Current);
        emptyUntyped.Reset();
        Error("empty nongeneric reset", () => _ = emptyUntyped.Current);
    }

    public static void EnumeratorVersion()
    {
        var list = new LinkedList<int>();
        var first = list.AddLast(3);
        var second = list.AddLast(7);
        list.AddLast(11);
        var direct = list.GetEnumerator();
        IEnumerator generic = ((IEnumerable<int>)list).GetEnumerator();
        IEnumerator nongeneric = ((IEnumerable)list).GetEnumerator();
        direct.MoveNext();
        generic.MoveNext();
        nongeneric.MoveNext();
        first.Value = 4;
        second.ValueRef = 8;
        Show("current is captured", direct.Current);
        Show("remove missing", list.Remove(-1));
        Show("direct after value edit", direct.MoveNext() && direct.Current == 8);
        Show("generic after value edit", generic.MoveNext() && (int)generic.Current! == 8);
        Show("nongeneric after value edit", nongeneric.MoveNext() && (int)nongeneric.Current! == 8);
        list.AddLast(12);
        Error("direct next after insert", () => direct.MoveNext());
        Error("generic reset after insert", () => generic.Reset());
        Error("nongeneric next after insert", () => nongeneric.MoveNext());
        Show("current after insert", direct.Current);

        var afterInsert = list.GetEnumerator();
        list.RemoveFirst();
        Error("next after remove", () => afterInsert.MoveNext());
        var afterRemove = list.GetEnumerator();
        list.Clear();
        Error("next after clear", () => afterRemove.MoveNext());
        var emptyConcrete = list.GetEnumerator();
        IEnumerator emptyInterface = ((IEnumerable)list).GetEnumerator();
        list.AddLast(43);
        Error("concrete empty snapshot invalidated", () => emptyConcrete.MoveNext());
        Observe("interface empty snapshot next", () => emptyInterface.MoveNext());
        Observe("interface empty snapshot reset", () => { emptyInterface.Reset(); return emptyInterface.MoveNext(); });
    }

    public static void EnumeratorIdentity()
    {
        var list = new LinkedList<int>(new[] { 5 });
        var concrete = list.GetEnumerator();
        using IEnumerator<int> generic = ((IEnumerable<int>)list).GetEnumerator();
        IEnumerator nongeneric = ((IEnumerable)list).GetEnumerator();
        Show("concrete type", concrete.GetType() == typeof(LinkedList<int>.Enumerator));
        Show("generic type", generic.GetType() == concrete.GetType());
        Show("nongeneric type", nongeneric.GetType() == concrete.GetType());
        Show("nonempty instances", !ReferenceEquals(generic, nongeneric));

        var empty = new LinkedList<int>();
        using IEnumerator<int> emptyList = ((IEnumerable<int>)empty).GetEnumerator();
        using IEnumerator<int> emptyArray = ((IEnumerable<int>)Array.Empty<int>()).GetEnumerator();
        IEnumerator emptyUntyped = ((IEnumerable)empty).GetEnumerator();
        Show("empty concrete type", empty.GetEnumerator().GetType() == concrete.GetType());
        Show("empty generic type", emptyList.GetType().Name);
        Show("empty nongeneric type", emptyUntyped.GetType().Name);
        Show("empty shares array type", emptyList.GetType() == emptyArray.GetType());
        Show("empty shares array instance", ReferenceEquals(emptyList, emptyArray));
        Show("empty shares nongeneric instance", ReferenceEquals(emptyList, emptyUntyped));

        LinkedList<int>.Enumerator uninitialized = default;
        IEnumerator boxed = uninitialized;
        Show("default current", uninitialized.Current);
        Error("default nongeneric current", () => _ = boxed.Current);
        Error("default next", () => uninitialized.MoveNext());
        Error("default reset", () => boxed.Reset());
    }

    public static void InterfacesCopyTo()
    {
        var list = new LinkedList<int>(new[] { 1, 4, 2, 9 });
        ICollection<int> generic = list;
        IReadOnlyCollection<int> readOnly = list;
        ICollection nongeneric = list;
        Show("read only", generic.IsReadOnly);
        Show("synchronized", nongeneric.IsSynchronized);
        Show("sync root", ReferenceEquals(nongeneric.SyncRoot, list));
        generic.Add(6);
        Show("interface remove", generic.Remove(4));
        Show("interface count", generic.Count == nongeneric.Count && generic.Count == readOnly.Count && generic.Count == 4 && generic.Contains(6));
        var raw = new int[] { -1, -1, -1, -1, -1, -1 };
        generic.CopyTo(raw, 1);
        Show("typed copy", Sequence(raw));
        var boxed = new object?[6];
        nongeneric.CopyTo(boxed, 2);
        Show("boxed copy", boxed[0] == null && boxed[1] == null && (int)boxed[2]! == 1 && (int)boxed[5]! == 6);
        nongeneric.CopyTo(raw, 0);
        Show("untyped array", Sequence(raw));
        Error("typed null", () => list.CopyTo(null!, 0));
        Error("typed negative", () => list.CopyTo(raw, -1));
        Error("typed out of range", () => list.CopyTo(raw, raw.Length + 1));
        Error("typed insufficient", () => list.CopyTo(raw, raw.Length));
        Error("untyped null", () => nongeneric.CopyTo(null!, 0));
        Error("untyped wrong element", () => nongeneric.CopyTo(new string[6], 0));
        Error("untyped rank", () => nongeneric.CopyTo(new int[2, 3], 0));
        Error("untyped lower bound", () => nongeneric.CopyTo(Array.CreateInstance(typeof(int), new[] { 6 }, new[] { 1 }), 0));
        var numbers = new LinkedList<int>(new[] { -1, 7 });
        var words = new uint[2];
        Observe("untyped numeric array", () =>
        {
            ((ICollection)numbers).CopyTo(words, 0);
            return words[0] == uint.MaxValue && words[1] == 7;
        });
        var objects = new LinkedList<object>(new object[] { "first", 3 });
        var strings = new string?[2];
        Error("untyped covariance", () => ((ICollection)objects).CopyTo(strings, 0));
        Show("covariant partial write", strings[0] == "first" && strings[1] == null);
        generic.Clear();
        generic.CopyTo(raw, raw.Length);
        Show("empty at end", nongeneric.Count);
    }

    public static void LinqOperations()
    {
        var list = new LinkedList<int>(new[] { 1, 2, 9, 6 });
        Show("count", list.Count());
        Show("first", list.First());
        Show("filtered sum", list.Where(value => value > 2).Sum());
        Show("last", list.Last());
        var empty = new LinkedList<int>();
        Error("empty last", () => _ = empty.Last());
        Show("reversed query", Sequence(list.Where(value => value > 2).Reverse().ToArray()));

        var reversed = Enumerable.Reverse(list);
        list.AddLast(10);
        Show("reverse sees added tail", Sequence(reversed));
        list.Last!.Value = 12;
        list.RemoveFirst();
        Show("reverse sees reenumeration edits", Sequence(reversed));
    }

    public static void DerivedIdentityAndEquality()
    {
        var list = new DerivedList<int>(new[] { 3, 4 });
        Show("derived node owner", ReferenceEquals(list, list.First!.List));
        Show("derived sync root", ReferenceEquals(list, ((ICollection)list).SyncRoot));
        Show("derived interface", ((ICollection<int>)list).Contains(4));

        var equatable = new LinkedList<EquatableKey>(new[] { new EquatableKey(3), new EquatableKey(8) });
        Show("equatable Find", ReferenceEquals(equatable.First, equatable.Find(new EquatableKey(13))));
        Show("equatable FindLast", ReferenceEquals(equatable.Last, equatable.FindLast(new EquatableKey(18))));
        var overridden = new LinkedList<OverriddenKey>(new[] { new OverriddenKey(3), new OverriddenKey(8) });
        Show("object Equals", ReferenceEquals(overridden.Last, overridden.Find(new OverriddenKey(18))));
        Show("object Equals remove", overridden.Remove(new OverriddenKey(13)) && overridden.Count == 1);

        var strings = new LinkedList<string>(new[] { "amber", "blue" });
        IReadOnlyCollection<object> readOnly = strings;
        IEnumerable<object> enumerable = strings;
        using IEnumerator<object> enumerator = enumerable.GetEnumerator();
        Show("covariant count", readOnly.Count);
        Show("covariant enumerator type", enumerator.GetType() == typeof(LinkedList<string>.Enumerator));
        Show("covariant first", enumerator.MoveNext() ? enumerator.Current : null);
    }

    public static void ReflectionClosedTypes()
    {
        var listType = typeof(LinkedList<>).MakeGenericType(typeof(int));
        var nodeType = typeof(LinkedListNode<>).MakeGenericType(typeof(int));
        Show("closed identity", listType == typeof(LinkedList<int>) && nodeType == typeof(LinkedListNode<int>));
        Show("different closure", listType != typeof(LinkedList<string>) && nodeType.GetGenericArguments()[0] == typeof(int));
        var list = (LinkedList<int>)Activator.CreateInstance(listType)!;
        var addValue = listType.GetMethod("AddLast", new[] { typeof(int) })!;
        var addNode = listType.GetMethod("AddLast", new[] { nodeType })!;
        var first = addValue.Invoke(list, new object[] { 7 })!;
        var next = nodeType.GetConstructor(new[] { typeof(int) })!.Invoke(new object[] { 19 });
        addNode.Invoke(list, new[] { next });
        Show("reflected owner", ReferenceEquals(nodeType.GetProperty("List")!.GetValue(first), list));
        Show("reflected node identity", ReferenceEquals(first, list.First) && ReferenceEquals(next, list.Last));
        Show("reflected next", ReferenceEquals(nodeType.GetProperty("Next")!.GetValue(first), next));
        nodeType.GetProperty("Value")!.SetValue(next, 23);
        Show("reflected setter", list.Last!.Value);
        Show("byref signature", nodeType.GetProperty("ValueRef")!.PropertyType.IsByRef);
        var factory = listType.GetMethod("GetEnumerator", Type.EmptyTypes)!;
        var enumerator = (IEnumerator)factory.Invoke(list, null)!;
        Show("reflected enumerator", factory.ReturnType == typeof(LinkedList<int>.Enumerator) && enumerator.MoveNext());
        Show("reflected enumerator current", enumerator.Current);
    }

    private struct Reward
    {
        public int Coins;
        public int Wins;
    }

    private sealed class DerivedList<T>(IEnumerable<T> values) : LinkedList<T>(values);

    private sealed class EquatableKey(int number) : IEquatable<EquatableKey>
    {
        private readonly int value = number;
        public bool Equals(EquatableKey? other) => other != null && value % 10 == other.value % 10;
    }

    private sealed class OverriddenKey(int number)
    {
        private readonly int value = number;
        public override bool Equals(object? other) => other is OverriddenKey key && value % 10 == key.value % 10;
        public override int GetHashCode() => value % 10;
    }

    private static void Add(ref int value, int amount) => value += amount;

    private static bool Detached<T>(LinkedListNode<T> node) => node.List == null && node.Previous == null && node.Next == null;

    private static string Sequence(IEnumerable<int> sequence)
    {
        string result = "";
        foreach (int value in sequence)
        {
            if (result.Length != 0) result += ",";
            result += value.ToString();
        }
        return result;
    }

    private static void Show(string name, object? value) => Console.WriteLine(name + "=" + value);

    private static void Error(string name, Action action) => Observe(name, () => { action(); return "completed"; });

    private static void Observe(string name, Func<object?> action)
    {
        try { Show(name, action()); }
        catch (ArgumentException error) { Show(name, error.GetType().Name + "/" + error.ParamName); }
        catch (Exception error) { Show(name, error.GetType().Name); }
    }
}
