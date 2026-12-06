using System.Dynamic;
using System.Runtime.CompilerServices;

internal static class CallSiteProbe
{
    internal static void Run()
    {
        var binder = new ScoreBinder();
        var site = CallSite<Func<CallSite, int, int>>.Create(binder);
        Console.WriteLine($"initial={ReferenceEquals(site.Target, site.Update)}/{ReferenceEquals(site.Binder, binder)}");
        Console.WriteLine($"target={site.Target(site, 5)}/{site.Target(site, 6)}/{binder.Bindings}");
        Console.WriteLine($"update={site.Target(site, -7)}/{site.Target(site, -8)}/{binder.Bindings}");
        Console.WriteLine($"cached={site.Target(site, 9)}/{binder.Bindings}");
        site.Target = (_, value) => value * 2;
        Console.WriteLine($"replace={site.Target(site, 8)}");
        var reflected = (CallSite<Func<CallSite, int, int>>)CallSite.Create(typeof(Func<CallSite, int, int>), binder);
        Console.WriteLine($"factory={reflected.GetType() == site.GetType()}/{ReferenceEquals(reflected.Binder, binder)}/{reflected.Target(reflected, 4)}/{binder.Bindings}");
        try
        {
            CallSite<Func<CallSite, int, int>>.Create(null!);
        }
        catch (ArgumentNullException error)
        {
            Console.WriteLine($"null={error.ParamName}");
        }
    }

    private sealed class ScoreBinder : DynamicMetaObjectBinder
    {
        internal int Bindings { get; private set; }

        public override DynamicMetaObject Bind(DynamicMetaObject target, DynamicMetaObject[] args) =>
            throw new InvalidOperationException("This binder supplies precompiled guest delegates.");

        public override T BindDelegate<T>(CallSite<T> site, object[] args)
        {
            Bindings++;
            Func<CallSite, int, int> apply = (int)args[0] >= 0 ? Positive : Negative;
            var rule = (T)(object)apply;
            CacheTarget(rule);
            return rule;
        }

        private static int Positive(CallSite site, int value) => value >= 0 ? value + 10 : Update(site, value);
        private static int Negative(CallSite site, int value) => value < 0 ? 20 - value : Update(site, value);

        private static int Update(CallSite site, int value) => ((CallSite<Func<CallSite, int, int>>)site).Update(site, value);
    }

    internal static void BinderMetadata()
    {
        var convert = new Conversion(typeof(int), true);
        DynamicMetaObjectBinder conversionRule = convert;
        Console.WriteLine($"convert={convert.Type == typeof(int)}/{convert.Explicit}/{conversionRule.ReturnType == typeof(int)}");
        var assign = new Assign("score", true);
        var lookup = new Lookup("Score", false);
        Console.WriteLine($"members={assign.Name}/{assign.IgnoreCase}/{lookup.Name}/{lookup.IgnoreCase}");
        Console.WriteLine($"return={assign.ReturnType == typeof(object)}/{lookup.ReturnType == typeof(object)}");
    }

    private sealed class Conversion(Type type, bool explicitCast) : ConvertBinder(type, explicitCast)
    {
        public override DynamicMetaObject FallbackConvert(DynamicMetaObject target, DynamicMetaObject errorSuggestion) =>
            throw new InvalidOperationException();
    }

    private sealed class Assign(string name, bool ignoreCase) : SetMemberBinder(name, ignoreCase)
    {
        public override DynamicMetaObject FallbackSetMember(DynamicMetaObject target, DynamicMetaObject value, DynamicMetaObject errorSuggestion) =>
            throw new InvalidOperationException();
    }

    private sealed class Lookup(string name, bool ignoreCase) : GetMemberBinder(name, ignoreCase)
    {
        public override DynamicMetaObject FallbackGetMember(DynamicMetaObject target, DynamicMetaObject errorSuggestion) =>
            throw new InvalidOperationException();
    }

    internal static void RuleDependencies()
    {
        var obj = new Identity();
        int hash = RuntimeHelpers.GetHashCode(obj);
        Console.WriteLine($"hash={hash == RuntimeHelpers.GetHashCode(obj)}/{obj.Calls}/{RuntimeHelpers.GetHashCode(null!)}");

        var comparer = new Descending();
        int[] scores = [10, 6, 4];
        Console.WriteLine($"search={Array.BinarySearch(scores, 6, comparer)}/{Array.BinarySearch(scores, 8, comparer)}/{Array.BinarySearch(Array.Empty<int>(), 0, comparer)}");
        try
        {
            Array.BinarySearch<int>(null!, 0, comparer);
        }
        catch (ArgumentNullException error)
        {
            Console.WriteLine($"null-array={error.ParamName}");
        }
    }

    private sealed class Identity
    {
        internal int Calls { get; private set; }

        public override int GetHashCode() => ++Calls;
    }

    private sealed class Descending : IComparer<int>
    {
        public int Compare(int left, int right) => right.CompareTo(left);
    }
}
