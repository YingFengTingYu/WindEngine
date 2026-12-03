using System.Globalization;
using System.Reflection;

public static class BinderInvocationCases
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags Invoke = Instance | BindingFlags.InvokeMethod;

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(RewardRules): RewardRules(); break;
            case nameof(Construction): Construction(); break;
            case nameof(FieldsAndProperties): FieldsAndProperties(); break;
            case nameof(Failures): Failures(); break;
            default: throw new ArgumentException();
        }
    }

    public static void RewardRules()
    {
        var rules = new Rewards();
        var binder = new RuleBinder("score", 2) { Exchange = true, Replace = true };
        var modifier = new ParameterModifier(2);
        modifier[1] = true;
        object?[] inputs = [4, 10];
        var result = typeof(Rewards).InvokeMember(nameof(Rewards.Apply), Invoke, binder, rules, inputs,
            [modifier], CultureInfo.InvariantCulture, ["bonus", "score"]);
        Require((int)result! == 18 && rules.Total == 18, "selected and applied reward");
        Require((int)inputs[0]! == 4 && (int)inputs[1]! == 18, "copied reward back in caller order");
        Require(binder.MethodCalls == 1 && binder.ReorderCalls == 1 && binder.GotNames && binder.GotModifiers && binder.GotCulture,
            "callback observations");

        var zeroArgs = typeof(Rewards).InvokeMember(nameof(Rewards.Checkpoint), Invoke, binder, rules, null);
        Require((int)zeroArgs! == 18 && binder.MethodCalls == 1, "unique parameterless member shortcut");
        Console.WriteLine("result=18");
    }

    public static void Construction()
    {
        var binder = new RuleBinder("lives", 2);
        object?[] input = [3];
        const BindingFlags construct = Instance | BindingFlags.CreateInstance;
        var player = (Player)Activator.CreateInstance(typeof(Player), construct, binder, input, CultureInfo.InvariantCulture)!;
        Require(player.Lives == 3 && (int)input[0]! == 4, "constructed player and updated the byref argument");
        Require(binder.MethodCalls == 1 && binder.ReorderCalls == 1 && binder.GotCulture && !binder.GotNames, "constructor callbacks");

        var alternate = (Player)typeof(Player).InvokeMember(null!, construct, binder, null, input)!;
        Require(alternate.Lives == 4 && (int)input[0]! == 5 && binder.MethodCalls == 2, "Type.InvokeMember construction");

        var closed = (Level<int>)Activator.CreateInstance(typeof(Level<int>), construct, new RuleBinder("code", 2), [4], null)!;
        var generic = (Level<int>)Activator.CreateInstance(typeof(Level<int>), construct, new RuleBinder("marker", 2), [4], null)!;
        Require(closed.Stage == 8 && generic.Stage == 1, "the selected constructor was preserved across generic substitution");
        Console.WriteLine("result=5");
    }

    public static void FieldsAndProperties()
    {
        var board = new Board();
        var binder = new RuleBinder("slot", 2);
        object? read = typeof(Board).InvokeMember(nameof(Board.Score), Instance | BindingFlags.GetField, binder, board, null,
            CultureInfo.InvariantCulture);
        Require((int)read! == 7 && binder.GotFieldRead && binder.GotCulture, "read the hidden base field");
        typeof(Board).InvokeMember(nameof(Board.Score), Instance | BindingFlags.SetField, binder, board, [12]);
        Require(((BoardBase)board).Score == 12 && board.Score == 100 && binder.FieldCalls == 2, "wrote the selected base field");

        typeof(Board).InvokeMember("Item", Instance | BindingFlags.SetProperty, binder, board, [1, 20]);
        var item = typeof(Board).InvokeMember("", Instance | BindingFlags.GetProperty, binder, board, [1]);
        Require((int)item! == 20 && binder.MethodCalls == 2 && binder.ReorderCalls == 2, "selected indexed property accessors");
        typeof(Board).InvokeMember(nameof(Board.Tiles), Instance | BindingFlags.SetField, binder, board, [1, 21]);
        var tile = typeof(Board).InvokeMember(nameof(Board.Tiles), Instance | BindingFlags.GetField, binder, board, [1]);
        Require((int)tile! == 21 && binder.FieldCalls == 2, "single array field bypasses BindToField");
        Console.WriteLine("result=20");
    }

    public static void Failures()
    {
        var rules = new Rewards();
        var binder = new RuleBinder("score", 1);
        object?[] inputs = [2];
        try
        {
            typeof(Rewards).InvokeMember(nameof(Rewards.Break), Invoke, binder, rules, inputs);
            throw new Exception("Expected TargetInvocationException.");
        }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException)
        {
            Require(binder.MethodCalls == 1 && binder.ReorderCalls == 0 && (int)inputs[0]! == 2, "target failure skipped reorder and copyback");
        }
        try
        {
            typeof(Rewards).InvokeMember(nameof(Rewards.Break), Invoke | BindingFlags.DoNotWrapExceptions, binder, rules, inputs);
            throw new Exception("Expected the original exception.");
        }
        catch (InvalidOperationException)
        {
            Require(binder.MethodCalls == 2 && binder.ReorderCalls == 0, "target exception propagated directly");
        }

        binder.FailBinding = true;
        try
        {
            typeof(Rewards).InvokeMember(nameof(Rewards.Break), Invoke, binder, rules, inputs);
            throw new Exception("Expected the binder exception.");
        }
        catch (InvalidOperationException)
        {
            Require(binder.MethodCalls == 3 && binder.ReorderCalls == 0, "binder exception propagated directly");
        }

        try
        {
            typeof(Rewards).InvokeMember("Hidden", Invoke, binder, rules, [2]);
            throw new Exception("Expected MissingMethodException.");
        }
        catch (MissingMethodException)
        {
            Require(binder.MethodCalls == 3, "filtered inaccessible method before calling binder");
        }

        binder.FailBinding = false;
        binder.RejectBinding = true;
        try
        {
            typeof(Rewards).InvokeMember(nameof(Rewards.Break), Invoke, binder, rules, inputs);
            throw new Exception("Expected the member lookup exception.");
        }
        catch (MissingMethodException error) when (error.InnerException == null && error.Message.Contains("Break"))
        {
            Require(binder.MethodCalls == 4 && binder.ReorderCalls == 0, "member lookup replaced binder exception");
        }
        var constructorBinder = new RuleBinder("lives", 2) { RejectBinding = true };
        try
        {
            Activator.CreateInstance(typeof(Player), Instance | BindingFlags.CreateInstance, constructorBinder, [1], null);
            throw new Exception("Expected the constructor lookup exception.");
        }
        catch (MissingMethodException error) when (error.InnerException is MissingMethodException cause && cause.Message == "Rejected by binder.")
        {
            Require(constructorBinder.MethodCalls == 1 && constructorBinder.ReorderCalls == 0, "constructor lookup retained binder cause");
        }
        Console.WriteLine("result=failures");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private sealed class Rewards
    {
        public int Total;
        public int Apply(ref int score, int bonus) => Total = score += bonus * 2;
        public int Apply(string special, int bonus) => throw new Exception(special);
        public int Apply(int first, int second, int third) => throw new Exception("Wrong arity.");
        public int Checkpoint() => Total;
        public void Break(ref int score)
        {
            score += 100;
            throw new InvalidOperationException("Target failed.");
        }
        private int Hidden(int score) => score;
    }

    private sealed class Player
    {
        public Player(ref int lives) { Lives = lives++; }
        public Player(string mode) { throw new Exception(mode); }
        public int Lives { get; }
    }

    private sealed class Level<T>
    {
        public Level(T marker) { Stage = 1; }
        public Level(int code) { Stage = code * 2; }
        public int Stage { get; }
    }

    private class BoardBase
    {
        public int Score = 7;
    }

    private sealed class Board : BoardBase
    {
        public new int Score = 100;
        public int[] Tiles = [0, 1];
        private int item;
        public int this[int slot] { get => item; set => item = value; }
        public int this[string name] { get => throw new Exception(name); set => throw new Exception(name); }
    }

    private sealed class RuleBinder(string parameterName, int candidateCount) : Binder
    {
        public int MethodCalls;
        public int FieldCalls;
        public int ReorderCalls;
        public bool Exchange;
        public bool Replace;
        public bool FailBinding;
        public bool RejectBinding;
        public bool GotNames;
        public bool GotModifiers;
        public bool GotCulture;
        public bool GotFieldRead;
        private object?[]? original;

        public override MethodBase BindToMethod(BindingFlags bindingAttr, MethodBase[] match, ref object?[] args,
            ParameterModifier[]? modifiers, CultureInfo? culture, string[]? names, out object? state)
        {
            MethodCalls++;
            if (FailBinding) throw new InvalidOperationException("Binder failed.");
            if (RejectBinding) throw new MissingMethodException("Rejected by binder.");
            Require(match.Length == candidateCount, "candidate count");
            GotCulture |= ReferenceEquals(culture, CultureInfo.InvariantCulture);
            if (names != null)
            {
                Require(names.Length == 2 && names[0] == "bonus" && names[1] == "score", "named arguments reached binder");
                GotNames = true;
            }
            if (modifiers != null)
            {
                Require(modifiers.Length == 1 && !modifiers[0][0] && modifiers[0][1], "modifier bits reached binder");
                GotModifiers = true;
            }
            if (Exchange)
            {
                if (Replace)
                {
                    original = args;
                    args = [args[1], args[0]];
                }
                else
                {
                    (args[0], args[1]) = (args[1], args[0]);
                }
            }
            state = this;
            foreach (var method in match)
            {
                if (method.GetParameters()[0].Name == parameterName)
                {
                    return method;
                }
            }
            throw new MissingMethodException();
        }

        public override void ReorderArgumentArray(ref object?[] args, object state)
        {
            Require(ReferenceEquals(state, this), "binder state identity");
            ReorderCalls++;
            if (Exchange)
            {
                (args[0], args[1]) = (args[1], args[0]);
                if (Replace)
                {
                    original![0] = args[0];
                    original[1] = args[1];
                    args = original;
                    original = null;
                }
            }
        }

        public override FieldInfo BindToField(BindingFlags bindingAttr, FieldInfo[] match, object value, CultureInfo? culture)
        {
            FieldCalls++;
            GotCulture |= ReferenceEquals(culture, CultureInfo.InvariantCulture);
            Require(match.Length == 2, "hidden fields both available");
            if ((bindingAttr & BindingFlags.GetField) != 0)
            {
                Require(value.GetType().FullName == "System.Empty", "field get sentinel");
                GotFieldRead = true;
            }
            else
            {
                Require((int)value == 12, "field set value");
            }
            foreach (var field in match)
            {
                if (field.DeclaringType == typeof(BoardBase))
                {
                    return field;
                }
            }
            throw new MissingFieldException();
        }

        public override object ChangeType(object value, Type type, CultureInfo? culture) => throw new NotSupportedException();
        public override MethodBase? SelectMethod(BindingFlags bindingAttr, MethodBase[] match, Type[] types,
            ParameterModifier[]? modifiers) => throw new NotSupportedException();
        public override PropertyInfo? SelectProperty(BindingFlags bindingAttr, PropertyInfo[] match, Type? returnType,
            Type[]? indexes, ParameterModifier[]? modifiers) => throw new NotSupportedException();
    }
}
