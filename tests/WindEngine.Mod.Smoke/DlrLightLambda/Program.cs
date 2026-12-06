using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Microsoft.Scripting.Ast;

public static class LightLambdaCases
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Scoring): Scoring(); break;
            case nameof(BoxValues): BoxValues(); break;
            default: throw new ArgumentException("Unknown light lambda case.");
        }
    }

    public static void BoxValues()
    {
        var number = new StrongBox<int>();
        Console.WriteLine(number.Value);
        ref int slot = ref number.Value;
        slot = 17;
        IStrongBox view = number;
        Console.WriteLine((int)view.Value);
        view.Value = 27;
        Console.WriteLine(slot);
        try { view.Value = "27"; }
        catch (InvalidCastException) { Console.WriteLine("cast"); }
        try { view.Value = null; }
        catch (NullReferenceException) { Console.WriteLine("null"); }
        Console.WriteLine(number.Value);

        var text = new StrongBox<string>("text");
        IStrongBox reference = text;
        Console.WriteLine((string)reference.Value);
        reference.Value = null;
        Console.WriteLine(text.Value == null);
    }

    public static void Scoring()
    {
        var rounds = Expression.Parameter(typeof(int), "rounds");
        var combo = Expression.Parameter(typeof(int), "combo");
        var score = Expression.Variable(typeof(int), "score");
        var round = Expression.Variable(typeof(int), "round");
        var add = Expression.Variable(typeof(Func<int, int>), "add");
        var value = Expression.Parameter(typeof(int), "value");
        var end = Expression.Label("end");

        var updateScore = Expression.Lambda<Func<int, int>>(
            Expression.Assign(score, Expression.Add(score, Scale(value, 7))), value);
        var loop = Expression.Loop(
            Expression.IfThenElse(Expression.GreaterThan(round, rounds), Expression.Break(end),
                Expression.Block(Expression.Invoke(add, round), Expression.Assign(round, Expression.Add(round, Expression.Constant(1))), Expression.Empty())), end);
        var body = Expression.Block(new[] { score, round, add },
            Expression.Assign(score, Expression.Constant(0)),
            Expression.Assign(round, Expression.Constant(1)),
            Expression.Assign(add, updateScore),
            loop,
            Expression.IfThen(Expression.GreaterThan(combo, Expression.Constant(1)),
                Expression.Assign(score, Expression.Add(score,
                    Scale(Expression.Add(combo, Expression.Constant(-1)), 4)))),
            score);

        var lambda = Utils.LightLambda<Func<int, int, int>>(typeof(int), body, "awardRounds", new[] { rounds, combo });
        var scoreRounds = lambda.Compile(int.MaxValue);
        Print(scoreRounds(4, 3), 78);
        Print(scoreRounds(2, 1), 21);
        Print(scoreRounds(0, -1), 0);
        Print(scoreRounds(4, 3), 78);
    }

    private static Expression Scale(Expression value, int factor)
    {
        Expression sum = value;
        for (int i = 1; i < factor; i++) sum = Expression.Add(sum, value);
        return sum;
    }

    private static void Print(int result, int expected)
    {
        if (result != expected) throw new InvalidOperationException($"Expected score {expected} but got {result}.");
        Console.WriteLine(result);
    }
}
