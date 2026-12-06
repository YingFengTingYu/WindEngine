using System.Dynamic;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Microsoft.Scripting.Actions;

internal static class ArithmeticProbe
{
    internal static void Run()
    {
        var add = new OperatorBinder(ExpressionType.Add);
        var site = CallSite<Func<CallSite, object, object, object>>.Create(add);
        object score = site.Target(site, 60, 15);
        object wide = site.Target(site, 6_000_000_000L, 5_000_000_000L);
        object reused = site.Target(site, 60, 2);
        Console.WriteLine($"add={score}/{score.GetType().Name}/{wide}/{wide.GetType().Name}/{reused}/{add.Bindings}");

        Console.WriteLine($"multiply={Apply(ExpressionType.Multiply, 10, 6)}");
        Console.WriteLine($"modulo={Apply(ExpressionType.Modulo, -1, 8)}");
    }

    private static object Apply(ExpressionType operation, object left, object right)
    {
        var site = CallSite<Func<CallSite, object, object, object>>.Create(new OperatorBinder(operation));
        return site.Target(site, left, right);
    }

    private sealed class OperatorBinder(ExpressionType operation) : BinaryOperationBinder(operation)
    {
        private readonly DefaultBinder binder = new();
        internal int Bindings { get; private set; }

        public override DynamicMetaObject FallbackBinaryOperation(DynamicMetaObject target, DynamicMetaObject arg,
            DynamicMetaObject errorSuggestion)
        {
            Bindings++;
            if (errorSuggestion != null) return errorSuggestion;
            var rule = binder.DoOperation(Operation, target, arg);
            return new DynamicMetaObject(Expression.Convert(rule.Expression, typeof(object)), rule.Restrictions);
        }
    }
}
