using System.Numerics;

public static partial class GenericMathProbe
{
    public static void Main(string[] args) => typeof(GenericMathProbe).GetMethod(args[0])!.Invoke(null, null);

    public static void GuestOperator() => Console.WriteLine(Add(new Score(8), new Score(13)).Value);

    public static void DefaultCheckedOperator() => Console.WriteLine(AddChecked(new Score(8), new Score(13)).Value);

    public static void CustomCheckedOperator()
    {
        var first = new CheckedScore(8);
        var second = new CheckedScore(13);
        Console.WriteLine(Add(first, second).Value);
        Console.WriteLine(AddChecked(first, second).Value);
    }

    public static void Int32Operator()
    {
        int first = 8;
        int second = 13;
        Console.WriteLine("direct=" + (first + second));
        Console.WriteLine("generic=" + Add(first, second));
        Console.WriteLine(Add(int.MaxValue, 1));
    }

    public static void DoubleOperator() => Console.WriteLine(Add(1.25, 2.5) == 3.75);

    public static void CheckedOverflow()
    {
        Console.WriteLine(AddChecked(17, 4));
        try { Console.WriteLine(AddChecked(int.MaxValue, 1)); }
        catch (OverflowException) { Console.WriteLine("overflow"); }
    }

    public static void StaticProperty() => Console.WriteLine(One<int>());

    public static void BinaryInteger() => Console.WriteLine(LeadingZeroCount(8u));

    public static void Parsing() => Console.WriteLine(Parse<int>("42"));

    public static void StaticDelegate() => Console.WriteLine(ParseViaDelegate<int>("43"));

    public static void StaticFunctionPointer() => Console.WriteLine(ParseViaPointer<int>("44"));

    public static void StaticConversionPointer() => Console.WriteLine(ConvertViaPointer<int>(-19));

    public static void NumericAssignability()
    {
        var contract = typeof(INumber<int>);
        Console.WriteLine("int type=" + contract.IsAssignableFrom(typeof(int)));
        Console.WriteLine("boxed int=" + contract.IsInstanceOfType((object)42));
        Console.WriteLine("short type=" + contract.IsAssignableFrom(typeof(short)));
        Console.WriteLine("boxed short=" + contract.IsInstanceOfType((object)(short)42));
    }

    public static void StaticInterfaceReflection()
    {
        var type = typeof(int);
        var map = type.GetInterfaceMap(typeof(IAdditionOperators<int, int, int>));
        for (int i = 0; i < map.InterfaceMethods.Length; i++)
        {
            if (map.InterfaceMethods[i].Name != "op_Addition") continue;
            var target = map.TargetMethods[i];
            Console.WriteLine(target.IsStatic && target.IsPrivate && target.DeclaringType == type);
            Console.WriteLine((int)target.Invoke(null, new object[] { 8, 13 })!);
            return;
        }
        throw new MissingMethodException("The Int32 addition interface slot has no target.");
    }

    public static void AwardRule() => Console.WriteLine(Average<short, int>(20, 34));

    private static T Add<T>(T first, T second) where T : IAdditionOperators<T, T, T> => first + second;

    private static T AddChecked<T>(T first, T second) where T : IAdditionOperators<T, T, T> => checked(first + second);

    private static T One<T>() where T : INumberBase<T> => T.One;

    private static T LeadingZeroCount<T>(T number) where T : IBinaryInteger<T> => T.LeadingZeroCount(number);

    private static T Parse<T>(string text) where T : IParsable<T> => T.Parse(text, null);

    private static T ParseViaDelegate<T>(string text) where T : IParsable<T>
    {
        Func<string, IFormatProvider?, T> parser = T.Parse;
        return parser(text, null);
    }

    private static unsafe T ParseViaPointer<T>(string text) where T : IParsable<T>
    {
        delegate* managed<string, IFormatProvider?, T> parser = &T.Parse;
        return parser(text, null);
    }

    private static unsafe T ConvertViaPointer<T>(short value) where T : INumberBase<T>
    {
        delegate* managed<short, T> converter = &T.CreateChecked<short>;
        return converter(value);
    }

    private static TResult Average<T, TResult>(T first, T second)
        where T : INumber<T> where TResult : INumber<TResult> => TResult.CreateChecked((first + second) / T.CreateChecked(2));

    private readonly struct Score(int value) : IAdditionOperators<Score, Score, Score>
    {
        internal readonly int Value = value;

        static Score IAdditionOperators<Score, Score, Score>.operator +(Score left, Score right) =>
            new(left.Value + right.Value + 100);
    }

    private readonly struct CheckedScore(int value) : IAdditionOperators<CheckedScore, CheckedScore, CheckedScore>
    {
        internal readonly int Value = value;

        static CheckedScore IAdditionOperators<CheckedScore, CheckedScore, CheckedScore>.operator +(
            CheckedScore left, CheckedScore right) => new(left.Value + right.Value + 100);

        static CheckedScore IAdditionOperators<CheckedScore, CheckedScore, CheckedScore>.operator checked +(
            CheckedScore left, CheckedScore right) => new(checked(left.Value + right.Value + 200));
    }
}
