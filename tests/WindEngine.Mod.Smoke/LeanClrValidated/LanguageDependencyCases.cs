using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Reflection;

public static partial class ValidatedCases
{
    public static void LanguageInitializeValueLocals()
    {
        var type = typeof(KeyValuePair<IEnumerator, IDisposable>);
        object first = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        object second = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        var entry = (KeyValuePair<IEnumerator, IDisposable>)first;
        Console.WriteLine($"{first.GetType() == type}/{ReferenceEquals(first, second)}/{entry.Key is null}/{entry.Value is null}");
    }

    public static void LanguageBinarySearchOffsets()
    {
        int[] positions = [3, 5, 11, 23];
        Console.WriteLine($"{Array.BinarySearch(positions, 11)}/{Array.BinarySearch(positions, 4)}");
        Console.WriteLine($"{Array.BinarySearch(positions, 1, 2, 3)}/{Array.BinarySearch(positions, 1, 2, 23)}");
        var reverse = Comparer<int>.Create((left, right) => right.CompareTo(left));
        int[] descending = [23, 11, 5, 3];
        Console.WriteLine($"{Array.BinarySearch(descending, 5, reverse)}/{Array.BinarySearch(descending, 1, 2, 8, reverse)}");
        try { Array.BinarySearch(positions, -1, 1, 5); }
        catch (ArgumentOutOfRangeException error) { Console.WriteLine(error.ParamName); }
        CheckComparisonComparer();
    }

    private static void CheckComparisonComparer()
    {
        try { Comparer<int>.Create(null!); }
        catch (ArgumentNullException error) { Console.WriteLine($"callback:{error.ParamName}"); }

        var nullOrder = Comparer<object>.Create((left, right) => left is null ? 17 : right is null ? -17 : 31);
        IComparer<string> projected = nullOrder;
        IComparer untyped = nullOrder;
        Console.WriteLine($"compare:{nullOrder.Compare(null, null)}/{projected.Compare(null, "a")}/{projected.Compare("a", "b")}");
        Console.WriteLine($"untyped:{untyped.Compare(null, null)}/{untyped.Compare(null, "b")}/{untyped.Compare("a", null)}/{untyped.Compare("a", "b")}");
        Console.WriteLine($"type:{nullOrder.GetType().Name}/{nullOrder.GetType().IsSubclassOf(typeof(Comparer<object>))}");
        IComparer defaultOrder = Comparer<int>.Default;
        Console.WriteLine($"default-untyped:{defaultOrder.Compare(null, 2)}/{defaultOrder.Compare(1, 2)}");

        Comparison<object> broadCallback = (left, right) => right is null ? 9 : 4;
        IComparer narrow = Comparer<string>.Create(broadCallback);
        try { narrow.Compare(1, "b"); }
        catch (ArgumentException error) { Console.WriteLine($"type-error:{error.ParamName ?? "none"}"); }
        Console.WriteLine($"delegate-variance:{narrow.Compare("a", "b")}");

        var valueComparer = Comparer<ComparisonScore>.Create((left, right) => ++left.Total - ++right.Total);
        var score = new ComparisonScore { Total = 5 };
        object boxed = score;
        Console.WriteLine($"value:{valueComparer.Compare(score, default)}/{((IComparer)valueComparer).Compare(boxed, default(ComparisonScore))}/{score.Total}/{((ComparisonScore)boxed).Total}");
        ComparisonScore[] scores = [default, score];
        Console.WriteLine($"value-search:{Array.BinarySearch(scores, score, valueComparer)}/{scores[0].Total}/{scores[1].Total}");

        var failure = new FormatException("comparison callback");
        var throwing = Comparer<int>.Create((left, right) => throw failure);
        try { throwing.Compare(1, 2); }
        catch (FormatException error) { Console.WriteLine($"direct-error:{ReferenceEquals(error, failure)}"); }
        try { Array.BinarySearch(new[] { 1, 2 }, 1, throwing); }
        catch (InvalidOperationException error) { Console.WriteLine($"search-error:{ReferenceEquals(error.InnerException, failure)}"); }
    }

    private struct ComparisonScore
    {
        internal int Total;
    }

    public static void LanguageSortReflectedMembers()
    {
        Type type = typeof(CopySource);
        var add = type.GetMethod(nameof(CopySource.Add))!;
        var clear = type.GetMethod(nameof(CopySource.Clear))!;
        var contains = type.GetMethod(nameof(CopySource.Contains))!;
        MethodBase[] methods = [clear, contains, add];
        Array.Sort(methods, (left, right) => string.CompareOrdinal(left.Name, right.Name));
        Console.WriteLine($"{methods[0].Name}/{methods[1].Name}/{methods[2].Name}");

        MemberInfo[] members = [add, clear, contains];
        Array.Sort(members, (left, right) => string.CompareOrdinal(right.Name, left.Name));
        Console.WriteLine($"{members[0].Name}/{members[1].Name}/{members[2].Name}");
        try { Array.Sort(members, (Comparison<MemberInfo>)null!); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
        var failure = new FormatException("comparer failed");
        try { Array.Sort(methods, (left, right) => throw failure); }
        catch (InvalidOperationException error)
        {
            var inner = error.InnerException;
            Console.WriteLine($"{inner?.GetType().Name}/{inner?.Message}/{ReferenceEquals(inner, failure)}");
        }
    }

    public static void LanguageListAddRange()
    {
        var list = new List<int> { 2, 3 };
        list.AddRange(list);
        var source = new CopySource();
        list.AddRange(source);
        Console.WriteLine($"copy:{source.Offset}/{string.Join(',', list)}");

        var cursor = list.GetEnumerator();
        list.AddRange(Array.Empty<int>());
        Console.WriteLine($"empty:{cursor.MoveNext()}/{cursor.Current}");
        try { list.AddRange(ThrowAfterOne()); }
        catch (FormatException) { Console.WriteLine($"partial:{list.Count}/{list[^1]}"); }
        try { cursor.MoveNext(); }
        catch (InvalidOperationException) { Console.WriteLine("invalidated"); }
        try { list.AddRange(null!); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }

        var spare = new List<int>(64) { 2, 7 };
        var enumerator = spare.GetEnumerator();
        spare.TrimExcess();
        Console.WriteLine($"trim:{spare.Capacity}/{enumerator.MoveNext()}/{enumerator.Current}");

        static IEnumerable<int> ThrowAfterOne()
        {
            yield return 11;
            throw new FormatException();
        }
    }

    public static void LanguageListGetRange()
    {
        var list = new List<string> { "torch", "map", "potion" };
        var slice = list.GetRange(1, 2);
        slice[0] = "rope";
        Console.WriteLine($"{list[1]}/{slice[0]}/{slice[1]}/{list.GetRange(3, 0).Count}");
        try { list.GetRange(-1, 0); }
        catch (ArgumentOutOfRangeException error) { Console.WriteLine(error.ParamName); }
        try { list.GetRange(0, -1); }
        catch (ArgumentOutOfRangeException error) { Console.WriteLine(error.ParamName); }
        try { list.GetRange(2, 2); }
        catch (ArgumentException) { Console.WriteLine("past end"); }
        Console.WriteLine($"{list.FindIndex(item => item == "map")}/{list.FindIndex(item => item == "rope")}");
        try { list.FindIndex(null!); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("D51F9362-264E-4BF2-93DC-9BFB6EF7C7E4")]
    private class ImportedShopClass;

    private sealed class DerivedShopClass : ImportedShopClass;

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("C2349EB2-D7F8-4411-97DA-99FF7D6CA08D")]
    private interface IImportedShop;

    [System.ComponentModel.TypeConverter("Shop.Converter")]
    private class ConvertibleItem;
    private sealed class InheritedItem : ConvertibleItem;

    [return: System.ComponentModel.Description("quantity")]
    private static int ItemQuantity() => 1;

    public static void LanguageConversionMetadata()
    {
        Console.WriteLine($"{typeof(ImportedShopClass).IsCOMObject}/{typeof(DerivedShopClass).IsCOMObject}");
        Console.WriteLine($"{typeof(IImportedShop).IsCOMObject}/{typeof(ImportedShopClass[]).IsCOMObject}/{typeof(string).IsCOMObject}");
        Console.WriteLine(typeof(int).GetCustomAttributes<System.ComponentModel.TypeConverterAttribute>(true).Count());
        Console.WriteLine(typeof(InheritedItem).GetCustomAttributes<System.ComponentModel.TypeConverterAttribute>(true).Single().ConverterTypeName);
        var quantity = typeof(ValidatedCases).GetMethod(nameof(ItemQuantity), BindingFlags.Static | BindingFlags.NonPublic)!;
        Console.WriteLine(ReferenceEquals(quantity.ReturnParameter, quantity.ReturnTypeCustomAttributes));
        Console.WriteLine(quantity.ReturnTypeCustomAttributes.IsDefined(typeof(System.ComponentModel.DescriptionAttribute), false));
    }

    private sealed class CopySource : ICollection<int>
    {
        internal int Offset;
        public int Count => 2;
        public bool IsReadOnly => true;
        public void CopyTo(int[] destination, int index)
        {
            Offset = index;
            destination[index] = 5;
            destination[index + 1] = 7;
        }
        public IEnumerator<int> GetEnumerator() => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Add(int value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Remove(int value) => throw new NotSupportedException();
        public bool Contains(int value) => value == 5 || value == 7;
    }

    public static void LanguageDictionaryEntries()
    {
        object score = new Payload();
        var source = new Dictionary<string, object?> { ["score"] = score, ["empty"] = null };
        IDictionary dictionary = source;
        var cursor = dictionary.GetEnumerator();
        ReportFailure("before-first", () => _ = cursor.Entry);
        Console.WriteLine($"first={cursor.MoveNext()}/{cursor.Key}/{ReferenceEquals(cursor.Value, score)}");
        var (key, value) = cursor.Entry;
        Console.WriteLine($"entry={key}/{ReferenceEquals(value, score)}/{cursor.Current.GetType() == typeof(DictionaryEntry)}");

        var entry = (DictionaryEntry)cursor.Current;
        var copy = entry;
        copy.Key = "copy";
        copy.Value = 3;
        Console.WriteLine($"copy={entry.Key}/{ReferenceEquals(entry.Value, score)}/{copy.Key}/{copy.Value}");
        Console.WriteLine($"second={cursor.MoveNext()}/{cursor.Key}/{cursor.Value is null}");
        Console.WriteLine($"done={cursor.MoveNext()}");
        ReportFailure("after-last", () => _ = cursor.Current);
        cursor.Reset();
        Console.WriteLine($"reset={cursor.MoveNext()}/{cursor.Key}");

        var scalar = new Dictionary<int, int> { [1] = 42 };
        var scalarCursor = ((IDictionary)scalar).GetEnumerator();
        scalarCursor.MoveNext();
        Console.WriteLine($"boxes={ReferenceEquals(scalarCursor.Key, scalarCursor.Key)}/{ReferenceEquals(scalarCursor.Value, scalarCursor.Value)}");
        var pair = ((IEnumerator<KeyValuePair<int, int>>)scalarCursor).Current;
        Console.WriteLine($"pair={pair.Key}/{pair.Value}");
        scalar[2] = 67;
        ReportFailure("changed", () => scalarCursor.MoveNext());
        ((IDisposable)scalarCursor).Dispose();

        var blank = default(DictionaryEntry);
        var supplied = new DictionaryEntry("built", null);
        Console.WriteLine($"entries={blank.Key is null}/{blank.Value is null}/{supplied.Key}/{supplied.Value is null}");
    }

    public static void LanguageConcurrentDictionaryMapping()
    {
        var map = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Console.WriteLine($"empty={map.IsEmpty}/{map.Count}");
        Console.WriteLine($"added={map.TryAdd("UTF8", 65)}/{map.TryAdd("utf8", 99)}");
        IDictionary<string, int> aliases = map;
        aliases["US_ASCII"] = 7;
        aliases["UTF8"] = 65001;
        Console.WriteLine($"lookup={aliases["utf8"]}/{aliases.TryGetValue("none", out int missing)}/{missing}");
        Console.WriteLine($"removed={map.TryRemove("us_ascii", out int removed)}/{removed}/{map.Count}");

        var encodings = new ConcurrentDictionary<string, Lazy<int>>();
        IDictionary<string, Lazy<int>> lookup = encodings;
        var encoding = new Lazy<int>(() => 65001, LazyThreadSafetyMode.PublicationOnly);
        encodings["utf8"] = encoding;
        lookup["utf_8"] = lookup["utf8"];
        Console.WriteLine($"aliases={lookup.TryGetValue("utf_8", out var alias)}/{ReferenceEquals(alias, encoding)}/{alias!.Value}");
    }

    public static void LanguageConcurrentDictionaryFactories()
    {
        var map = new ConcurrentDictionary<string, int>();
        int calls = 0;
        Func<string, int> factory = key =>
        {
            calls++;
            map[key] = 59;
            return -1;
        };
        Console.WriteLine($"factory={map.GetOrAdd("reentrant", factory)}/{map.GetOrAdd("reentrant", factory)}/{calls}");
        Console.WriteLine($"value={map.GetOrAdd("value", 9)}/{map.GetOrAdd("value", 10)}");
        Console.WriteLine($"argument={map.GetOrAdd("argument", (key, offset) => key.Length + offset, 20)}");
        Func<string, int, int> update = (key, old) =>
        {
            if (old == 9)
            {
                map[key] = 10;
            }

            return old + 1;
        };
        Console.WriteLine($"update={map.AddOrUpdate("value", 0, update)}/{map.AddOrUpdate("new", 19, update)}");
        ReportFailure("null-factory", () => _ = map.GetOrAdd("value", (Func<string, int>)null!));
    }

    public static void LanguageConcurrentDictionaryEnumeration()
    {
        var map = new ConcurrentDictionary<string, int> { ["one"] = 1 };
        IEnumerable<KeyValuePair<string, int>> entries = map;
        using var cursor = entries.GetEnumerator();
        Console.WriteLine($"initial={cursor.Current.Key == null}/{cursor.Current.Value}");
        map["two"] = 2;
        int count = 0, total = 0;
        while (cursor.MoveNext())
        {
            count++;
            total += cursor.Current.Value;
        }

        Console.WriteLine($"mutated={count}/{total}");
        ((IEnumerator)cursor).Reset();
        Console.WriteLine($"reset={cursor.MoveNext()}/{cursor.Current.Value > 0}");
        int sum = 0;
        foreach (KeyValuePair<string, int> entry in (IEnumerable)map)
        {
            sum += entry.Value;
        }

        Console.WriteLine($"untyped={sum}");
    }

    public static void LanguageReadOnlyDictionary()
    {
        object shared = new Payload();
        var backing = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["lap"] = shared };
        var options = new ReadOnlyDictionary<string, object>(backing);
        IDictionary<string, object> dictionary = options;
        IReadOnlyDictionary<string, object> view = options;
        Console.WriteLine($"initial={options.Count}/{dictionary.IsReadOnly}/{view.ContainsKey("LAP")}/{ReferenceEquals(options["LAP"], shared)}");
        backing["bonus"] = 42;
        backing["lap"] = 7;
        Console.WriteLine($"aliased={((IDictionary)options).IsReadOnly}/{view.Count}/{dictionary.TryGetValue("BONUS", out var bonus)}/{(int)bonus!}/{(int)view["lap"]}");

        foreach (var option in view)
        {
            Console.WriteLine($"entry={option.Key}/{(int)option.Value}");
        }

        var snapshot = new Dictionary<string, object>(dictionary);
        backing["lap"] = 9;
        Console.WriteLine($"snapshot={(int)snapshot["lap"]}/{(int)options["lap"]}/{view.TryGetValue("missing", out var missing)}/{missing is null}");
        ReportFailure("null-backing", () => _ = new ReadOnlyDictionary<string, object>(null!));
        ReportFailure("missing-key", () => _ = view["missing"]);
        ReportFailure("null-key", () => dictionary.TryGetValue(null!, out _));
        ReportFailure("set", () => dictionary["lap"] = 99);
        ReportFailure("add", () => dictionary.Add("extra", 99));
        ReportFailure("remove", () => dictionary.Remove("lap"));
        ReportFailure("clear", () => dictionary.Clear());
        ReportFailure("legacy-set", () => ((IDictionary)options)["lap"] = 99);
        Console.WriteLine($"after={options.Count}/{(int)options["lap"]}");
    }

    public static void LanguageEnumerableConcat()
    {
        var trace = new List<string>();
        var left = ConcatTypes(trace, "left", [typeof(int), typeof(string)]);
        var right = ConcatTypes(trace, "right", [typeof(Payload)]);
        var joined = left.Concat(right);
        var chained = joined.Concat(new[] { typeof(object) });
        Console.WriteLine($"types={joined.GetType().Name}/{chained.GetType().Name}/{joined.GetType().GetGenericArguments()[0] == typeof(Type)}");
        Console.WriteLine($"before={trace.Count}");
        using (var cursor = joined.GetEnumerator())
        {
            Console.WriteLine($"before-first={trace.Count}");
            Console.WriteLine($"first={cursor.MoveNext()}/{cursor.Current.Name}");
        }
        Console.WriteLine($"early-dispose={string.Join(",", trace)}");

        trace.Clear();
        foreach (var item in chained)
        {
            Console.WriteLine($"value={item.Name}");
        }
        Console.WriteLine($"completed={string.Join(",", trace)}");

        var firstEmpty = new Type[0];
        var secondEmpty = new Type[0];
        var array = new[] { typeof(int) };
        Console.WriteLine($"array-identity={ReferenceEquals(firstEmpty.Concat(array), array)}/{ReferenceEquals(array.Concat(secondEmpty), array)}/{ReferenceEquals(firstEmpty.Concat(secondEmpty), secondEmpty)}");
        Console.WriteLine($"sequence-identity={ReferenceEquals(firstEmpty.Concat(right), right)}/{ReferenceEquals(left.Concat(secondEmpty), left)}");
        ReportFailure("null-first", () => Enumerable.Concat<Type>(null!, secondEmpty));
        ReportFailure("null-second", () => firstEmpty.Concat(null!));
    }

    private static IEnumerable<Type> ConcatTypes(List<string> trace, string label, Type[] items)
    {
        trace.Add(label + ".open");
        try
        {
            foreach (var item in items)
            {
                trace.Add($"{label}.{item.Name}");
                yield return item;
            }
        }
        finally
        {
            trace.Add(label + ".close");
        }
    }
}
