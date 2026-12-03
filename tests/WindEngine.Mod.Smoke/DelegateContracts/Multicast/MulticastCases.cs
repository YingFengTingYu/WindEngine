public static class MulticastCases
{
    private delegate int Rule(int score);
    private delegate int OtherRule(int score);
    private delegate string Label(string input);

    public static void Main(string[] args)
    {
        var entry = typeof(MulticastCases).GetMethod(args.Single(), Type.EmptyTypes);
        entry!.Invoke(null, null);
    }

    public static void CombineArray()
    {
        Rule a = Bronze;
        Rule b = Silver;
        Rule c = Gold;
        var pair = a + b;
        Delegate?[] items = [null, pair, null, c, a];
        Console.WriteLine("array-order=" + Sequence(Delegate.Combine(items)));
        Console.WriteLine("array-empty=" + (Delegate.Combine(Array.Empty<Delegate>()) == null));
        Console.WriteLine("array-null=" + (Delegate.Combine((Delegate?[]?)null) == null));
        Console.WriteLine("array-single=" + ReferenceEquals(a, Delegate.Combine(new Delegate?[] { null, a })));
        Console.WriteLine("array-single-multicast=" + ReferenceEquals(pair, Delegate.Combine(new Delegate?[] { null, pair, null })));
        Console.WriteLine("array-all-null=" + (Delegate.Combine(new Delegate?[] { null, null }) == null));
    }

    public static void CombineSpan()
    {
        Rule a = Bronze;
        Rule b = Silver;
        Rule c = Gold;
        var pair = a + b;
        Delegate?[] items = [c, null, pair, null, c, a];
        ReadOnlySpan<Delegate?> slice = new(items, 1, 4);
        Console.WriteLine("span-order=" + Sequence(Delegate.Combine(slice)));
        Console.WriteLine("span-empty=" + (Delegate.Combine(ReadOnlySpan<Delegate?>.Empty) == null));
        Console.WriteLine("span-single=" + ReferenceEquals(c, Delegate.Combine(slice.Slice(2))));
        Console.WriteLine("span-single-multicast=" + ReferenceEquals(pair, Delegate.Combine(slice.Slice(0, 3))));
        Console.WriteLine("span-all-null=" + (Delegate.Combine(slice.Slice(0, 1)) == null));
    }

    public static void CombineAndRemoveMismatch()
    {
        Rule a = Bronze;
        OtherRule b = Bronze;
        try { Delegate.Combine(a, b); }
        catch (ArgumentException) { Console.WriteLine("pair-mismatch"); }
        try { Delegate.Combine(new Delegate[] { a, b }); }
        catch (ArgumentException) { Console.WriteLine("array-mismatch"); }
        try { Delegate.Combine(new ReadOnlySpan<Delegate>(new Delegate[] { a, b })); }
        catch (ArgumentException) { Console.WriteLine("span-mismatch"); }
        try { Delegate.Remove(a, b); }
        catch (ArgumentException) { Console.WriteLine("remove-mismatch"); }
        try { Delegate.RemoveAll(a, b); }
        catch (ArgumentException) { Console.WriteLine("remove-all-mismatch"); }
    }

    public static void InvocationList()
    {
        Rule a = Bronze;
        Rule b = Silver;
        Rule chain = a + b + a;
        var list = chain.GetInvocationList();
        Console.WriteLine("list-single=" + ReferenceEquals(a.GetInvocationList()[0], a));
        Console.WriteLine("list-entry-identity=" + ReferenceEquals(list[0], a) + "/" +
            ReferenceEquals(list[1], b) + "/" + ReferenceEquals(list[2], a));
        list[0] = b;
        Console.WriteLine("list-snapshot=" + !ReferenceEquals(list, chain.GetInvocationList()) + "/" + Sequence(chain));
        Console.WriteLine("single-survivor=" + ReferenceEquals(Delegate.Remove(a + b, b), a) + "/" +
            ReferenceEquals(Delegate.Remove(a + b, a), b));
    }

    public static void RemoveRightmost()
    {
        Rule a = Bronze;
        Rule b = Silver;
        Rule c = Gold;
        Rule source = a + b + c + a + b + a;
        var pattern = a + b;
        Console.WriteLine("rightmost=" + Sequence(Delegate.Remove(source, pattern)) + "/" + Sequence(source));
        Console.WriteLine("overlap-rightmost=" + Sequence(Delegate.Remove(a + b + a + b + a, a + b + a)));
        Console.WriteLine("no-match=" + ReferenceEquals(source, Delegate.Remove(source, b + b)));
        Console.WriteLine("remove-null=" + ReferenceEquals(source, Delegate.Remove(source, null)) + "/" +
            (Delegate.Remove(null, pattern) == null) + "/" + (Delegate.Remove(pattern, pattern) == null));
    }

    public static void RemoveAllRepeatedly()
    {
        Rule a = Bronze;
        Rule b = Silver;
        Rule c = Gold;
        Rule pattern = a + b;
        Rule equivalent = new(Bronze);
        Console.WriteLine("repeated=" + ReferenceEquals(c, Delegate.RemoveAll(a + b + c + a + b, pattern)));
        Console.WriteLine("singleton-survivor=" + ReferenceEquals(b, Delegate.RemoveAll(a + b + a, equivalent)));
        Console.WriteLine("identical-singletons=" + (Delegate.RemoveAll(a + a, equivalent) == null) + "/" +
            (Delegate.RemoveAll(a + a + a, equivalent) == null));
        Console.WriteLine("joined=" + (Delegate.RemoveAll(a + a + b + b, pattern) == null));
        Console.WriteLine("overlap=" + Sequence(Delegate.RemoveAll(a + b + a + b + a, a + b + a)));
        Console.WriteLine("remove-all-null=" + ReferenceEquals(pattern, Delegate.RemoveAll(pattern, null)) + "/" +
            (Delegate.RemoveAll(null, pattern) == null));
        Console.WriteLine("remove-all-no-match=" + ReferenceEquals(pattern, Delegate.RemoveAll(pattern, b + b)));
    }

    public static void Equality()
    {
        Rule a = new(Bronze);
        Rule equivalent = new(Bronze);
        Rule b = Silver;
        Rule left = a + b + a;
        Rule right = equivalent + (b + equivalent);
        Rule reordered = b + a + a;
        OtherRule otherType = Bronze;
        Rule? missing = null;
        Console.WriteLine("single=" + !ReferenceEquals(a, equivalent) + "/" + a.Equals(equivalent) +
            "/" + (a == equivalent) + "/" + (a.GetHashCode() == equivalent.GetHashCode()));
        Console.WriteLine("multicast=" + left.Equals(right) + "/" + (left == right) +
            "/" + (left.GetHashCode() == right.GetHashCode()));
        Console.WriteLine("distinct=" + (left != reordered) + "/" + !left.Equals(a + b) +
            "/" + ((Delegate)a != (Delegate)otherType) + "/" + !a.Equals(new object()));
        Console.WriteLine("null=" + (missing == null) + "/" + (a != missing) + "/" + !a.Equals(null));

        var first = new Scoreboard();
        var second = new Scoreboard();
        Rule bound = first.RecordWin;
        Rule sameTarget = first.RecordWin;
        Rule differentTarget = second.RecordWin;
        Console.WriteLine("targets=" + (bound == sameTarget) + "/" + (bound != differentTarget) +
            "/" + (bound.GetHashCode() == sameTarget.GetHashCode()));

        Rule generic = Bonus<int>;
        Rule sameInstantiation = new(Bonus<int>);
        Rule otherInstantiation = Bonus<long>;
        Console.WriteLine("generic=" + (generic == sameInstantiation) + "/" + (generic != otherInstantiation) +
            "/" + (generic.GetHashCode() == sameInstantiation.GetHashCode()));
    }

    public static void CollectionKeys()
    {
        Rule a = new(Bronze);
        Rule b = new(Silver);
        Rule firstKey = a + b;
        Rule secondKey = new Rule(Bronze) + new Rule(Silver);
        Rule reordered = b + a;
        var lookup = new Dictionary<Delegate, int> { [firstKey] = 25 };
        bool found = lookup.TryGetValue(secondKey, out int points);
        var set = new HashSet<Rule> { firstKey };
        Console.WriteLine("dictionary=" + found + "/" + points + "/" + !lookup.ContainsKey(reordered));
        Console.WriteLine("set=" + set.Contains(secondKey) + "/" + set.Add(secondKey) + "/" +
            set.Add(reordered) + "/" + set.Count);
    }

    public static void CloneAndHasSingleTarget()
    {
        Rule a = Bronze;
        Rule b = Silver;
        Rule chain = a + b;
        Console.WriteLine("has-single-target=" + a.HasSingleTarget + "/" + chain.HasSingleTarget +
            "/" + (a + a).HasSingleTarget + "/" + Delegate.Remove(chain, a)!.HasSingleTarget);
        var singleClone = (Rule)a.Clone();
        var chainClone = (Rule)chain.Clone();
        Console.WriteLine("single-clone=" + !ReferenceEquals(a, singleClone) + "/" + (a == singleClone) +
            "/" + singleClone(10) + "/" + ReferenceEquals(singleClone, singleClone.GetInvocationList()[0]));
        var clonedCalls = chainClone.GetInvocationList();
        Console.WriteLine("multicast-clone=" + !ReferenceEquals(chain, chainClone) + "/" +
            (chain == chainClone) + "/" + ReferenceEquals(a, clonedCalls[0]) + "/" + ReferenceEquals(b, clonedCalls[1]));
        var interfaceClone = (Rule)((ICloneable)chain).Clone();
        Console.WriteLine("interface-clone=" + !ReferenceEquals(chain, interfaceClone) + "/" +
            (chain == interfaceClone) + "/" + Sequence(interfaceClone));
    }

    public static void EnumerateEmpty()
    {
        var fromNull = Delegate.EnumerateInvocationList<Rule>(null);
        Delegate.InvocationListEnumerator<Rule> empty = default;
        Console.WriteLine("null-enumerator=" + Describe(fromNull.Current) + "/" + fromNull.MoveNext() +
            "/" + Describe(fromNull.Current) + "/" + fromNull.MoveNext());
        Console.WriteLine("default-enumerator=" + Describe(empty.Current) + "/" + empty.MoveNext() +
            "/" + Describe(empty.Current) + "/" + empty.MoveNext());
    }

    public static void EnumerateSingle()
    {
        Rule a = Bronze;
        var one = Delegate.EnumerateInvocationList(a);
        Console.WriteLine("single-start=" + Describe(one.Current) + "/" + one.MoveNext() + "/" + ReferenceEquals(one.Current, a));
        Console.WriteLine("single-end=" + one.MoveNext() + "/" + Describe(one.Current) + "/" +
            one.MoveNext() + "/" + Describe(one.Current));
    }

    public static void EnumerateMulticast()
    {
        Rule a = Bronze;
        Rule b = Silver;
        Rule c = Gold;
        Rule chain = a + b + c;
        var cursor = Delegate.EnumerateInvocationList(chain);
        Console.WriteLine("start=" + Describe(cursor.Current) + "/" + cursor.MoveNext() + "/" + ReferenceEquals(cursor.Current, a));
        var assignedCopy = cursor;
        var enumeratorCopy = cursor.GetEnumerator();
        Console.WriteLine("copy-state=" + cursor.MoveNext() + "/" + ReferenceEquals(cursor.Current, b) +
            "/" + ReferenceEquals(assignedCopy.Current, a) + "/" + ReferenceEquals(enumeratorCopy.Current, a));
        Console.WriteLine("copy-progress=" + assignedCopy.MoveNext() + "/" + ReferenceEquals(assignedCopy.Current, b) +
            "/" + enumeratorCopy.MoveNext() + "/" + ReferenceEquals(enumeratorCopy.Current, b));
        Console.WriteLine("end=" + cursor.MoveNext() + "/" + ReferenceEquals(cursor.Current, c) +
            "/" + cursor.MoveNext() + "/" + Describe(cursor.Current) +
            "/" + cursor.MoveNext() + "/" + Describe(cursor.Current));
        string values = "";
        foreach (Delegate entry in Delegate.EnumerateInvocationList<Delegate>(chain))
            values += "/" + ((Rule)entry)(10);
        Console.WriteLine("foreach=" + values);
    }

    public static void ClosedVirtual()
    {
        Player player = new Ranger();
        Label group = player.Award;
        var baseMethod = typeof(Player).GetMethod(nameof(Player.Award))!;
        var overrideMethod = typeof(Ranger).GetMethod(nameof(Player.Award))!;
        var fromBase = baseMethod.CreateDelegate<Label>(player);
        var fromOverride = overrideMethod.CreateDelegate<Label>(player);
        Console.WriteLine("virtual-result=" + group("quest") + "/" + fromBase("quest") + "/" + fromOverride("quest"));
        Console.WriteLine("virtual-method=" + group.Method.DeclaringType!.Name + "/" + fromBase.Method.DeclaringType!.Name +
            "/" + fromOverride.Method.DeclaringType!.Name);
        Console.WriteLine("virtual-identity=" + (group == fromBase) + "/" + (group == fromOverride) +
            "/" + (group.GetHashCode() == fromBase.GetHashCode()) + "/" + ReferenceEquals(fromBase.Target, player));
        Console.WriteLine("virtual-removal=" + ReferenceEquals(Delegate.Remove(group + fromOverride, fromBase), group));
    }

    public static void DistinctOverloads()
    {
        var player = new Overloads();
        Label text = player.Award;
        var objectMethod = typeof(Overloads).GetMethod(nameof(Overloads.Award), [typeof(object)])!;
        var boxed = objectMethod.CreateDelegate<Label>(player);
        Console.WriteLine("overloads=" + text("quest") + "/" + boxed("quest") + "/" +
            (text.Method.Name == boxed.Method.Name) + "/" + (text != boxed) + "/" + !text.Equals(boxed));
        var chain = text + boxed;
        Console.WriteLine("overload-removal=" + ReferenceEquals(Delegate.Remove(chain, text), boxed) +
            "/" + ReferenceEquals(Delegate.Remove(chain, boxed), text));
    }

    public static void Gameplay()
    {
        var board = new Scoreboard();
        board.Awarded += board.RecordWin;
        board.Awarded += board.RecordBonus;
        board.Awarded += board.RecordWin;
        board.Awarded -= board.RecordWin;
        Console.WriteLine("round-one=" + board.Play(5) + "/" + board.Total + "/" + board.Trace);
        board.Awarded -= board.RecordBonus;
        Console.WriteLine("round-two=" + board.Play(7) + "/" + board.Total + "/" + board.Trace);
        board.Awarded -= board.RecordWin;
        Console.WriteLine("round-three=" + board.Play(11) + "/" + board.Total + "/" + board.Trace);
    }

    private static int Bronze(int score) => score + 1;
    private static int Silver(int score) => score + 2;
    private static int Gold(int score) => score + 3;
    private static int Bonus<T>(int score) => score + 4;
    private static string Describe(Rule? rule) => rule == null ? "null" : rule(10).ToString();

    private static string Sequence(Delegate? callback)
    {
        if (callback == null)
            return "null";

        string result = "";
        foreach (Rule entry in callback.GetInvocationList())
            result += "/" + entry(10);
        return result;
    }

    private class Player
    {
        public virtual string Award(string input) => "player-" + input;
    }

    private sealed class Ranger : Player
    {
        public override string Award(string input) => "ranger-" + input;
    }

    private sealed class Overloads
    {
        public string Award(string input) => "text-" + input;
        public string Award(object input) => "object-" + input;
    }

    private sealed class Scoreboard
    {
        public event Rule? Awarded;
        public int Total { get; private set; }
        public string Trace { get; private set; } = "";

        public int Play(int score) => Awarded?.Invoke(score) ?? 0;

        public int RecordWin(int score)
        {
            Total += score;
            Trace += "win";
            return Total;
        }

        public int RecordBonus(int score)
        {
            Total += 2 * score;
            Trace += "+bonus";
            return Total;
        }
    }
}
