using System.Dynamic;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

public static partial class ExpressionProbe
{
    private static void Main(string[] args) => typeof(ExpressionProbe).GetMethod(args.Single())!.Invoke(null, null);

    public sealed record ScoreCard(int Score);

    private sealed class ReplaceScore : ExpressionVisitor
    {
        protected override Expression VisitConstant(ConstantExpression node) =>
            node.Value is int and 7 ? Expression.Constant(42) : base.VisitConstant(node);
    }

    public static void VisitClosedLambda()
    {
        var card = Expression.Parameter(typeof(ScoreCard), "card");
        Console.WriteLine("created parameter");
        var field = Expression.Property(card, typeof(ScoreCard).GetProperty(nameof(ScoreCard.Score))!);
        Console.WriteLine("created property expression");
        var body = Expression.Add(field, Expression.Constant(7));
        var lambda = Expression.Lambda<Func<ScoreCard, int>>(body, card);
        Console.WriteLine("created lambda");
        var updated = (Expression<Func<ScoreCard, int>>)new ReplaceScore().Visit(lambda);
        var addition = (BinaryExpression)updated.Body;
        Console.WriteLine($"visit={lambda.Type == typeof(Func<ScoreCard, int>)}/{updated.ReturnType == typeof(int)}/{((ConstantExpression)addition.Right).Value}/{ReferenceEquals(card, updated.Parameters[0])}");
    }

    public static TResult Combine<TArg, TResult>(TArg value, TResult result) => result;

    public static void NamedLookup()
    {
        var call = Expression.Call(typeof(ExpressionProbe), nameof(Combine), [typeof(ScoreCard), typeof(int)],
            Expression.Constant(new ScoreCard(13)), Expression.Constant(42));
        Console.WriteLine("looked up method");
        var method = call.Method;
        Console.WriteLine($"method={method.IsGenericMethod}/{method.IsGenericMethodDefinition}/{method.GetGenericMethodDefinition().Name}/{method.ReturnType == typeof(int)}/{method.GetParameters()[0].ParameterType == typeof(ScoreCard)}");
        var target = method.CreateDelegate<Func<ScoreCard, int, int>>();
        Console.WriteLine($"delegate={target.Method == method}/{target(new ScoreCard(4), 23)}");
    }

    private sealed class ScoreBinder : DynamicMetaObjectBinder
    {
        public override DynamicMetaObject Bind(DynamicMetaObject target, DynamicMetaObject[] args)
        {
            var score = (ScoreCard)target.Value!;
            var restriction = BindingRestrictions.GetTypeRestriction(target.Expression, typeof(ScoreCard));
            return new DynamicMetaObject(Expression.Constant((object)score.Score, typeof(object)), restriction);
        }
    }

    public static void DlrBind()
    {
        var parameter = Expression.Parameter(typeof(object), "card");
        var label = Expression.Label(typeof(object), "return");
        Console.WriteLine("created return label");
        CallSiteBinder binder = new ScoreBinder();
        var result = (ConditionalExpression)binder.Bind([new ScoreCard(42)], Array.AsReadOnly(new[] { parameter }), label);
        var rule = (GotoExpression)result.IfTrue;
        Console.WriteLine($"bind={result.Test.NodeType}/{rule.Kind}/{ReferenceEquals(rule.Target, label)}/{((ConstantExpression)rule.Value!).Value}");
    }

    public static void CallSiteFactory()
    {
        var binder = new ScoreBinder();
        var call = (CallSite<Func<CallSite, object, object>>)CallSite.Create(typeof(Func<CallSite, object, object>), binder);
        if (call.Update is null || call.Target is null) throw new InvalidOperationException("Missing call-site delegates.");
        Console.WriteLine($"binder={ReferenceEquals(call.Binder, binder)}");
        var card = new ScoreCard(42);
        Console.WriteLine($"dispatch={call.Target(call, card)}/{call.Target(call, card)}");
    }

    public static void CompileClosedLambda()
    {
        var total = Expression.Variable(typeof(int), "total");
        var body = Expression.Block([total], Expression.Assign(total, Expression.Constant(7)),
            Expression.Multiply(total, Expression.Constant(3)));
        var score = Expression.Lambda<Func<int>>(body).Compile(preferInterpretation: true);
        Console.WriteLine($"score={score()}/{score()}");
    }
}
