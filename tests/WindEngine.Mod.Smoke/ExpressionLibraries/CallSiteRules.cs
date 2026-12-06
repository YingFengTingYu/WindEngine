using System.Collections.ObjectModel;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

public static partial class ExpressionProbe
{
    private sealed class ExpressionScoreBinder : CallSiteBinder
    {
        internal int DelegateAttempts { get; private set; }
        internal int Bindings { get; private set; }
        internal Func<int>? OnBind { get; set; }
        internal int NestedScore { get; private set; }

        public override T BindDelegate<T>(CallSite<T> site, object[] args)
        {
            DelegateAttempts++;
            return null!;
        }

        public override Expression Bind(object[] args, ReadOnlyCollection<ParameterExpression> parameters, LabelTarget returnLabel)
        {
            Bindings++;
            if (OnBind is { } nested)
            {
                OnBind = null;
                NestedScore = nested();
            }

            bool negative = (int)args[0] < 0;
            var value = parameters[0];
            var guard = negative
                ? Expression.LessThan(value, Expression.Constant(0))
                : Expression.GreaterThanOrEqual(value, Expression.Constant(0));
            Expression score = negative
                ? Expression.Subtract(Expression.Constant(200), value)
                : Expression.Add(value, Expression.Constant(100));
            if (parameters.Count == 2) score = Expression.Add(score, parameters[1]);

            return Expression.IfThen(guard, Expression.Return(returnLabel, score));
        }
    }

    public static void CallSiteExpressionRules()
    {
        var binder = new ExpressionScoreBinder();
        var site = CallSite<Func<CallSite, int, int>>.Create(binder);
        Console.WriteLine($"initial={ReferenceEquals(site.Target, site.Update)}");
        Console.WriteLine($"positive={site.Target(site, 5)}/{site.Target(site, 6)}/{binder.DelegateAttempts}/{binder.Bindings}");
        Console.WriteLine($"rebind={site.Target(site, -7)}/{site.Target(site, -8)}/{binder.DelegateAttempts}/{binder.Bindings}");
        Console.WriteLine($"site-cache={site.Target(site, 9)}/{site.Update(site, -1)}/{binder.Bindings}");

        var sibling = CallSite<Func<CallSite, int, int>>.Create(binder);
        Console.WriteLine($"binder-cache={sibling.Target(sibling, -4)}/{binder.DelegateAttempts}/{binder.Bindings}");

        var withBonus = CallSite<Func<CallSite, int, int, int>>.Create(binder);
        Console.WriteLine($"second-signature={withBonus.Target(withBonus, 2, 3)}/{withBonus.Target(withBonus, -4, 10)}/{binder.DelegateAttempts}/{binder.Bindings}");
        Console.WriteLine($"signature-cache={withBonus.Target(withBonus, 1, 6)}/{sibling.Target(sibling, 4)}/{binder.Bindings}");
    }

    public static void ReentrantCallSiteExpressionRules()
    {
        var binder = new ExpressionScoreBinder();
        var site = CallSite<Func<CallSite, int, int>>.Create(binder);
        binder.OnBind = () => site.Target(site, -4);
        Console.WriteLine($"nested-bind={site.Target(site, 5)}/{binder.NestedScore}/{binder.DelegateAttempts}/{binder.Bindings}");
        Console.WriteLine($"nested-cache={site.Target(site, -9)}/{site.Target(site, 3)}/{binder.Bindings}");
    }

    public static void RequiredCallSiteExpressionLibrary()
    {
        var binder = new ExpressionScoreBinder();
        var site = CallSite<Func<CallSite, int, int>>.Create(binder);
        for (int score = 5; score <= 6; score++)
        {
            try
            {
                Console.WriteLine(site.Target(site, score));
            }
            catch (NotSupportedException error)
            {
                Console.WriteLine(error.Message);
            }
        }
        Console.WriteLine($"{binder.DelegateAttempts}/{binder.Bindings}");
    }

    public static void CallSiteDynamicCodePolicy() => Console.WriteLine(RuntimeFeature.IsDynamicCodeSupported);
}
