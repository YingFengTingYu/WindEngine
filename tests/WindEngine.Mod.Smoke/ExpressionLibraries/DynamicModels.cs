using System.Dynamic;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

public static partial class ExpressionProbe
{
    public static void ExpandoDictionary()
    {
        IDictionary<string, object?> model = new ExpandoObject();
        model["Score"] = 12;
        model["Bonus"] = 3;
        Console.WriteLine($"dictionary={model["Score"]}/{model["Bonus"]}/{model.Count}");
        Console.WriteLine($"remove={model.Remove("Score")}/{model.ContainsKey("Score")}");
    }

    public static void ExpandoDynamicMembers()
    {
        var first = new ExpandoObject();
        var second = new ExpandoObject();
        IDictionary<string, object?> firstMembers = first;
        IDictionary<string, object?> secondMembers = second;
        var read = CallSite<Func<CallSite, object, object>>.Create(new ScoreGetBinder("Score"));
        var write = CallSite<Func<CallSite, object, int, object>>.Create(new ScoreSetBinder("Score"));
        var award = CallSite<Func<CallSite, object, int, object>>.Create(new ScoreInvokeBinder("Award"));
        secondMembers["Level"] = 1;
        write.Target(write, first, 12);
        write.Target(write, second, 30);
        Console.WriteLine($"objects={read.Target(read, first)}/{read.Target(read, second)}");

        firstMembers["Level"] = 2;
        Console.WriteLine($"reshaped={read.Target(read, first)}/{read.Target(read, second)}");
        firstMembers["Score"] = null;
        Console.WriteLine($"present-null={read.Target(read, first) == null}/{read.Target(read, second)}");
        firstMembers.Remove("Score");
        Console.WriteLine($"removed={IsMissing(() => read.Target(read, first))}/{read.Target(read, second)}");
        write.Target(write, first, 9);
        firstMembers["Award"] = (Func<int, int>)(points => points + 7);
        Console.WriteLine($"restored={read.Target(read, first)}/{award.Target(award, first, 3)}/{read.Target(read, second)}");
        Console.WriteLine($"missing-invoke={IsMissing(() => award.Target(award, second, 3))}");
    }

    public static void GuestDynamicObjectMembers()
    {
        var first = new DynamicScore(10);
        var second = new DynamicScore(45);
        var read = CallSite<Func<CallSite, object, object>>.Create(new ScoreGetBinder("Score"));
        var write = CallSite<Func<CallSite, object, int, object>>.Create(new ScoreSetBinder("Score"));
        var award = CallSite<Func<CallSite, object, int, object>>.Create(new ScoreInvokeBinder("Award"));
        Console.WriteLine($"objects={read.Target(read, first)}/{read.Target(read, second)}");
        write.Target(write, first, 20);
        Console.WriteLine($"set={read.Target(read, first)}/{read.Target(read, second)}");
        Console.WriteLine($"invoke={award.Target(award, first, 7)}/{award.Target(award, second, 2)}/{read.Target(read, first)}");
        var kind = CallSite<Func<CallSite, object, object>>.Create(new ScoreGetBinder("Kind"));
        var missing = CallSite<Func<CallSite, object, object>>.Create(new ScoreGetBinder("Missing"));
        var note = CallSite<Func<CallSite, object, object>>.Create(new ScoreGetBinder("Note"));
        var badWrite = CallSite<Func<CallSite, object, int, object>>.Create(new ScoreSetBinder("Missing"));
        var calculate = CallSite<Func<CallSite, object, int, object>>.Create(new ScoreInvokeBinder("Calculate"));
        Console.WriteLine($"fallback={kind.Target(kind, first)}/{IsMissing(() => missing.Target(missing, first))}/{IsMissing(() => badWrite.Target(badWrite, second, 5))}");
        Console.WriteLine($"present-null={note.Target(note, first) == null}");
        Console.WriteLine($"get-then-invoke={calculate.Target(calculate, first, 3)}/{calculate.Target(calculate, second, 2)}");
        Console.WriteLine($"missing-invoke={IsMissing(() => award.Target(award, second, -1))}");
    }

    public static void GuestDynamicObjectIndexAndConvert()
    {
        var first = new DynamicScore(9);
        var second = new DynamicScore(30);
        var get = CallSite<Func<CallSite, object, int, object>>.Create(new ScoreGetIndexBinder());
        var set = CallSite<Func<CallSite, object, int, int, object>>.Create(new ScoreSetIndexBinder());
        var integer = CallSite<Func<CallSite, object, int>>.Create(new ScoreConvertBinder(typeof(int)));
        var date = CallSite<Func<CallSite, object, DateTime>>.Create(new ScoreConvertBinder(typeof(DateTime)));
        set.Target(set, first, 1, 4);
        Console.WriteLine($"index={get.Target(get, first, 1)}/{get.Target(get, second, 1)}/{integer.Target(integer, first)}/{integer.Target(integer, second)}");
        Console.WriteLine($"missing-index={IsMissing(() => get.Target(get, first, 8))}/{IsMissing(() => set.Target(set, first, 8, 4))}");
        Console.WriteLine($"missing-conversion={IsMissing(() => date.Target(date, second))}");
    }

    private static bool IsMissing(Func<object> action)
    {
        try { _ = action(); }
        catch (MissingMemberException) { return true; }
        return false;
    }

    private static BindingRestrictions TypeRestriction(DynamicMetaObject target) =>
        BindingRestrictions.GetTypeRestriction(target.Expression, target.LimitType);

    private static Expression ThrowMissing(string name, Type type) => Expression.Throw(
        Expression.New(typeof(MissingMemberException).GetConstructor([typeof(string)])!, Expression.Constant(name)), type);

    private static DynamicMetaObject Missing(DynamicMetaObject target, string name, DynamicMetaObject? suggestion, Type type) =>
        suggestion ?? new DynamicMetaObject(ThrowMissing(name, type), TypeRestriction(target));

    private sealed class ScoreGetBinder(string name) : GetMemberBinder(name, false)
    {
        public override DynamicMetaObject FallbackGetMember(DynamicMetaObject target, DynamicMetaObject? errorSuggestion)
        {
            if (Name == nameof(DynamicScore.Kind) && target.LimitType == typeof(DynamicScore))
            {
                var model = Expression.Convert(target.Expression, typeof(DynamicScore));
                return new DynamicMetaObject(Expression.Property(model, nameof(DynamicScore.Kind)), TypeRestriction(target));
            }
            return Missing(target, Name, errorSuggestion, ReturnType);
        }
    }

    private sealed class ScoreSetBinder(string name) : SetMemberBinder(name, false)
    {
        public override DynamicMetaObject FallbackSetMember(DynamicMetaObject target, DynamicMetaObject value, DynamicMetaObject? errorSuggestion) =>
            Missing(target, Name, errorSuggestion, ReturnType);
    }

    private sealed class ScoreInvokeBinder(string name) : InvokeMemberBinder(name, false, new CallInfo(1))
    {
        public override DynamicMetaObject FallbackInvokeMember(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject? errorSuggestion) =>
            Missing(target, Name, errorSuggestion, ReturnType);

        public override DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject? errorSuggestion)
        {
            var functionType = typeof(Func<int, int>);
            var function = Expression.Convert(target.Expression, functionType);
            var value = Expression.Convert(args[0].Expression, typeof(int));
            var call = Expression.Convert(Expression.Invoke(function, value), typeof(object));
            var result = Expression.Condition(Expression.TypeIs(target.Expression, functionType), call, ThrowMissing(Name, ReturnType));
            return new DynamicMetaObject(result, BindingRestrictions.Empty);
        }
    }

    private sealed class ScoreGetIndexBinder() : GetIndexBinder(new CallInfo(1))
    {
        public override DynamicMetaObject FallbackGetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject? errorSuggestion) =>
            Missing(target, "index", errorSuggestion, ReturnType);
    }

    private sealed class ScoreSetIndexBinder() : SetIndexBinder(new CallInfo(1))
    {
        public override DynamicMetaObject FallbackSetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject value, DynamicMetaObject? errorSuggestion) =>
            Missing(target, "index", errorSuggestion, ReturnType);
    }

    private sealed class ScoreConvertBinder(Type type) : ConvertBinder(type, true)
    {
        public override DynamicMetaObject FallbackConvert(DynamicMetaObject target, DynamicMetaObject? errorSuggestion) =>
            Missing(target, "conversion", errorSuggestion, ReturnType);
    }

    public sealed class DynamicScore(int score) : DynamicObject
    {
        private int current = score;
        private int bonus;

        public string Kind => "score-card";

        public override bool TryGetMember(GetMemberBinder binder, out object? result)
        {
            switch (binder.Name)
            {
                case "Score": result = current; return true;
                case "Note": result = null; return true;
                case "Calculate": result = (Func<int, int>)Calculate; return true;
                default: result = null; return false;
            }
        }

        private int Calculate(int points) => current + points;

        public override bool TrySetMember(SetMemberBinder binder, object? value)
        {
            if (binder.Name != "Score" || value is not int number) return false;
            current = number;
            return true;
        }

        public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result)
        {
            result = binder.Name == "Award" && args is [int points] && points >= 0 ? current += points : null;
            return result != null;
        }

        public override bool TryGetIndex(GetIndexBinder binder, object[] indexes, out object? result)
        {
            result = indexes is [1] ? bonus : null;
            return result != null;
        }

        public override bool TrySetIndex(SetIndexBinder binder, object[] indexes, object? value)
        {
            if (indexes is not [1] || value is not int points) return false;
            bonus = points;
            return true;
        }

        public override bool TryConvert(ConvertBinder binder, out object? result)
        {
            result = binder.Type == typeof(int) ? current + bonus : null;
            return result != null;
        }
    }
}
