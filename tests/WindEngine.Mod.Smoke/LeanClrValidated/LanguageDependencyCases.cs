using System.Collections;
using System.Collections.ObjectModel;

public static partial class ValidatedCases
{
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
