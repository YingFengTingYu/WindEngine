#nullable enable
using System.Runtime.CompilerServices;

internal static class InteropContracts
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int IgnoreExtra(int required, __arglist) => required;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CountExtra(__arglist) => new ArgIterator(__arglist).GetRemainingCount();

    private readonly record struct Reward(int Value);

    private sealed class Counter
    {
        private readonly int initial;

        public Counter(int required, __arglist) => initial = required + Remaining(__arglist);

        public int Count(__arglist) => initial + Remaining(__arglist);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Enumerate(int required, __arglist)
    {
        RuntimeArgumentHandle handle = __arglist;
        var iterator = new ArgIterator(handle);
        var copy = iterator;
        if (Remaining(handle) != 4 || iterator.GetRemainingCount() != 4 || Type.GetTypeFromHandle(iterator.GetNextArgType()) != typeof(int) ||
            iterator.GetRemainingCount() != 4)
        {
            throw new Exception("Peeking changed the iterator or reported the wrong call-site type.");
        }

        var first = iterator.GetNextArg();
        if (__reftype(first) != typeof(int) || __refvalue(first, int) != 3 || copy.GetRemainingCount() != 4)
        {
            throw new Exception("Reading a variable argument changed an independent cursor.");
        }
        __refvalue(first, int) = 5;
        if (__refvalue(copy.GetNextArg(), int) != 5 || (int)TypedReference.ToObject(first) != 5)
        {
            throw new Exception("Iterators over the same argument did not share the argument slot.");
        }

        // The overload for unmanaged callers uses the call-site type when the iterator has a managed signature.
        var text = iterator.GetNextArg(typeof(int).TypeHandle);
        var reward = iterator.GetNextArg(typeof(Reward).TypeHandle);
        var optionalNull = iterator.GetNextArg();
        if (__reftype(text) != typeof(string) || __refvalue(text, string) != "extra" ||
            TypedReference.GetTargetType(reward) != typeof(Reward) || __refvalue(reward, Reward).Value != 7 ||
            __reftype(optionalNull) != typeof(string) || __refvalue(optionalNull, string) != null ||
            iterator.GetRemainingCount() != 0)
        {
            throw new Exception("Variable arguments lost their declared types or values.");
        }

        try { _ = iterator.GetNextArg(); throw new Exception("An exhausted iterator returned an argument."); }
        catch (InvalidOperationException) { }
        try { _ = iterator.GetNextArgType(); throw new Exception("An exhausted iterator returned a type."); }
        catch (InvalidOperationException) { }
        try { _ = __refvalue(first, long); throw new Exception("TypedReference accepted a wrong type."); }
        catch (InvalidCastException) { }
        copy.End();
        return required + __refvalue(first, int) + __refvalue(reward, Reward).Value;
    }

    private static int Remaining(RuntimeArgumentHandle handle) => new ArgIterator(handle).GetRemainingCount();

    private static int ReadAliasedVararg(__arglist)
    {
        var iterator = new ArgIterator(__arglist);
        if (iterator.GetRemainingCount() != 1 || Type.GetTypeFromHandle(iterator.GetNextArgType()) != typeof(int))
        {
            throw new Exception("Variable argument did not preserve its referenced type.");
        }
        TypedReference reference = iterator.GetNextArg(typeof(int).TypeHandle);
        __refvalue(reference, int) += 3;
        return __refvalue(reference, int);
    }

    public static unsafe int Varargs()
    {
        if (IgnoreExtra(17, __arglist(3, "extra")) != 17 || CountExtra(__arglist()) != 0 ||
            CountExtra(__arglist(3, "extra")) != 2 || Enumerate(17, __arglist(3, "extra", new Reward(7), (string?)null)) != 29 ||
            new Counter(10, __arglist(22)).Count(__arglist(1, 2)) != 13)
        {
            throw new Exception("Managed variable arguments changed the fixed arguments or returned the wrong result.");
        }

        try { _ = new ArgIterator(default(RuntimeArgumentHandle)); throw new Exception("Uninitialized argument handle accepted."); }
        catch (ArgumentException) { }
        RuntimeArgumentHandle forged = default;
        *(nint*)&forged = 1;
        try { _ = new ArgIterator(forged); throw new Exception("Fabricated argument handle accepted."); }
        catch (NotSupportedException) { }
        return 9;
    }

    public static int Tokens()
    {
        CancellationToken empty = default;
        var off = new CancellationToken(false);
        var on = new CancellationToken(true);
        if (empty.CanBeCanceled || off.IsCancellationRequested || empty != CancellationToken.None || off != empty ||
            !on.CanBeCanceled || !on.IsCancellationRequested || on.Equals(off))
        {
            throw new Exception("Wrong token state.");
        }

        empty.ThrowIfCancellationRequested();
        try { on.ThrowIfCancellationRequested(); throw new Exception("Should be canceled."); }
        catch (OperationCanceledException e) when (e.CancellationToken == on) { }
        if (new OperationCanceledException(on).CancellationToken != on)
        {
            throw new Exception("Cancellation token lost.");
        }

        var task = Task.FromCanceled<int>(on);
        if (!task.IsCanceled)
        {
            throw new Exception("Wrong task state.");
        }

        try { task.GetAwaiter().GetResult(); throw new Exception("Should throw when awaited."); }
        catch (TaskCanceledException e) when (e.CancellationToken == on) { }
        try { Task.FromCanceled(off); throw new Exception("Inactive token accepted."); }
        catch (ArgumentOutOfRangeException) { }
        return 10;
    }

    private struct Number { public int Value; }
    private sealed class Key
    {
        public override int GetHashCode() => 1;
        public override bool Equals(object? obj) => obj is Key;
    }

    public static int StackAndAddresses()
    {
        var numbers = new Stack<int>(new[] { 1, 2 });
        numbers.EnsureCapacity(8);
        numbers.Push(3);
        var cursor = numbers.GetEnumerator();
        if (!cursor.MoveNext() || cursor.Current != 3)
        {
            throw new Exception("Stack order");
        }

        var copy = cursor;
        if (!copy.MoveNext() || copy.Current != 2 || cursor.Current != 3)
        {
            throw new Exception("Cursor copy");
        }

        if (numbers.Pop() != 3 || !numbers.TryPeek(out int top) || top != 2)
        {
            throw new Exception("Stack top");
        }

        try { cursor.MoveNext(); throw new Exception("Changed stack"); } catch (InvalidOperationException) { }
        int[] array = new int[3];
        numbers.CopyTo(array, 1);
        if (array[1] != 2 || array[2] != 1 || numbers.ToArray()[0] != 2 || !numbers.Contains(1) ||
            numbers.First() != 2)
        {
            throw new Exception("Stack enumeration");
        }

        int sum = 0;
        foreach (var value in (IEnumerable<int>)numbers)
        {
            sum = sum * 10 + value;
        }

        numbers.Clear();
        if (sum != 21 || numbers.TryPop(out int empty) || empty != 0)
        {
            throw new Exception("Empty stack");
        }

        var structs = new Stack<Number>();
        var original = new Number { Value = 13 };
        structs.Push(original);
        original.Value = 12;
        if (structs.Peek().Value != 13)
        {
            throw new Exception("Value copied into stack");
        }

        var keys = new HashSet<Key>(ReferenceEqualityComparer.Instance);
        var one = new Key();
        if (!keys.Add(one) || !keys.Add(new Key()) || keys.Add(one))
        {
            throw new Exception("Reference identity");
        }

        var list = new List<int> { 3, 1, 2 };
        list.Sort(static (a, b) => b.CompareTo(a));
        if (list[0] != 3 || list[1] != 2 || list[2] != 1)
        {
            throw new Exception("Comparison sort");
        }

        if (!Uri.TryCreate("http://127.0.0.1:4321/a?q=b", UriKind.Absolute, out var uri) ||
                    !StringComparer.OrdinalIgnoreCase.Equals(uri.Scheme, Uri.UriSchemeHttp) || uri.Host != "127.0.0.1" ||
                    uri.Port != 4321 || uri.PathAndQuery != "/a?q=b")
        {
            throw new Exception("URI components");
        }

        if (Uri.TryCreate("/no scheme", UriKind.Relative, out var relative) && !relative.IsAbsoluteUri &&
                    !Uri.TryCreate("http://[", UriKind.Absolute, out var invalid) && invalid == null)
        {
            var endpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, uri.Port);
            if (endpoint.Port == 4321 && "/a/".TrimEnd('/') == "/a")
            {
                return 11;
            }
        }
        throw new Exception("Relative URI or endpoint");
    }
}
