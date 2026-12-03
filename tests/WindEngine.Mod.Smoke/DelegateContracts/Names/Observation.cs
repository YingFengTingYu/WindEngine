public static class Observation
{
    private delegate int RefHandler(ref int value);
    private delegate void OutHandler(out int value);
    private delegate int RefStringHandler(ref string value);
    private delegate ref readonly int ReadHandler();
    private delegate int GenericHandler<T>(int value);

    public static void Main() => Run();

    public static void Run()
    {
        var target = new Handlers(7);
        Show("static", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "Award"), 2);
        Show("static private base", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "PrivateStatic"), 2);
        Show("static protected base", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "ProtectedStatic"), 2);
        Show("static public base", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "PublicStatic"), 2);
        Show("static ignore case", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "AWARD", true), 2);
        Show("static case collision", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "Case", true, false)!, 2);
        Show("static case-sensitive collision", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "Case", false, false)!, 2);
        Show("static NUL terminator", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "Award\0suffix"), 2);
        Show("static Unicode ignore case", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "grün", true), 2);
        Show("instance", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Score"), 2);
        Show("instance private base", Delegate.CreateDelegate(typeof(Func<int, int>), target, "PrivateInstance"), 2);
        Show("instance ignore case", Delegate.CreateDelegate(typeof(Func<int, int>), target, "SCORE", true), 2);
        Show("instance override", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Update", false, true)!, 2);
        Show("instance inherited virtual", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Evaluate"), 2);
        Show("instance local nonvirtual vs inherited virtual", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Review", true), 2);
        Show("instance inherited virtual vs base nonvirtual", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Inspect", true), 2);
        Show("instance virtual collision", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Check", true), 2);
        Show("instance new virtual slot", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Tick", false), 2);
        Show("static generic owner", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "GenericStatic"), 2);
        Show("instance generic owner", Delegate.CreateDelegate(typeof(Func<int, int>), target, "GenericInstance"), 2);
        Show("static generic interface", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(IHandler<int>), "Accept"), 2);
        Show("closed generic delegate", Delegate.CreateDelegate(typeof(Converter<int, int>), typeof(Handlers), "Award"), 2);
        Show("constructed generic overload", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "Collapsed"), 2);

        var open = Delegate.CreateDelegate(typeof(GenericHandler<>), typeof(Handlers), "Award");
        Console.WriteLine("open delegate with fixed signature=" + open.GetType().IsGenericTypeDefinition + "/" + open.Method.Name);
        var abstractCallback = Delegate.CreateDelegate(typeof(Func<int, int>), typeof(IAbstractHandler), "Handle");
        Console.WriteLine("interface static abstract=" + abstractCallback.Method.IsAbstract + "/" + abstractCallback.Method.Name);

        var value = 2;
        var callback = (RefHandler)Delegate.CreateDelegate(typeof(RefHandler), target, "Mutate", false, true)!;
        var returned = callback(ref value);
        Console.WriteLine("byref=" + returned + "/" + value + "/" + callback.Method.Name);
        ((OutHandler)Delegate.CreateDelegate(typeof(OutHandler), typeof(Handlers), "Set"))(out value);
        Console.WriteLine("ref versus out=" + value);
        var reader = (ReadHandler)Delegate.CreateDelegate(typeof(ReadHandler), typeof(Handlers), "Read");
        Console.WriteLine("ref return=" + reader());
        var number = (Func<int, int>?)Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "EnumHandler", false, false);
        Console.WriteLine("enum and underlying=" + (number == null ? "null" : number(2).ToString()));
        var counter = (object)new Counter(4);
        var increment = (Func<int, int>)Delegate.CreateDelegate(typeof(Func<int, int>), counter, "Increment");
        Console.WriteLine("boxed receiver=" + increment(3) + "/" + increment(2) + "/" + ReferenceEquals(increment.Target, counter));
        Console.WriteLine("target=" + ReferenceEquals(callback.Target, target) + "/" + (reader.Target == null));

        Missing("case mismatch", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "AWARD", false, false));
        Missing("static excluded", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Award", false, false));
        Missing("instance excluded", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "Score", false, false));
        Missing("open instance excluded", Delegate.CreateDelegate(typeof(Func<Handlers, int, int>), target, "Score", false, false));
        Missing("closed static excluded", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "ClosedStatic", false, false));
        Missing("open generic method", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Handlers), "GenericOnly", false, false));
        Missing("contravariant parameter", Delegate.CreateDelegate(typeof(Action<string>), target, "TakesObject", false, false));
        Missing("covariant return", Delegate.CreateDelegate(typeof(Func<object>), typeof(Handlers), "ReturnsString", false, false));
        Missing("byref variance", Delegate.CreateDelegate(typeof(RefStringHandler), typeof(Handlers), "TakesObjectRef", false, false));
        Missing("default interface body", Delegate.CreateDelegate(typeof(Func<int, int>), target, "Default", false, false));
        Missing("parent interface static", Delegate.CreateDelegate(typeof(Func<int, int>), typeof(IChildHandler), "Accept", false, false));
        Missing("empty name", Delegate.CreateDelegate(typeof(Func<int, int>), target, "", false, false));
        Missing("different enum storage", Delegate.CreateDelegate(typeof(Func<byte, byte>), typeof(Handlers), "EnumHandler", false, false));

        Failure("missing instance throws", typeof(Func<int, int>), target, "Missing", true);
        StaticFailure("missing static throws", typeof(Func<int, int>), typeof(Handlers), "Missing", true);
        Failure("instance null type", null, null, null, false);
        Failure("instance null target", typeof(Func<int, int>), null, null, false);
        Failure("instance null method", typeof(Func<int, int>), target, null, false);
        StaticFailure("static null type", null, null, null, false);
        StaticFailure("static null target", typeof(Func<int, int>), null, null, false);
        StaticFailure("static null method", typeof(Func<int, int>), typeof(Handlers), null, false);
        StaticFailure("non-delegate", typeof(int), typeof(Handlers), "Award", false);
        StaticFailure("delegate base", typeof(Delegate), typeof(Handlers), "Award", false);
        StaticFailure("multicast delegate base", typeof(MulticastDelegate), typeof(Handlers), "Award", false);
        StaticFailure("open delegate type", typeof(Func<,>), typeof(Handlers), "Award", false);
        StaticFailure("open target type", typeof(int), typeof(BaseHandlers<>), "Award", false);
        StaticFailure("open framework target type", typeof(Func<int, int>), typeof(List<>), "Award", false);
    }

    private static void Show(string label, Delegate callback, int input)
    {
        var value = callback is Converter<int, int> converter ? converter(input) : ((Func<int, int>)callback)(input);
        Console.WriteLine(label + "=" + callback.Method.Name + "/" + value);
    }

    private static void Missing(string label, Delegate? result) => Console.WriteLine(label + "=" + (result == null));

    private static void Failure(string label, Type? type, object? target, string? name, bool throwOnFailure)
    {
        try { Missing(label, Delegate.CreateDelegate(type!, target!, name!, false, throwOnFailure)); }
        catch (ArgumentException error) { Console.WriteLine(label + "=" + error.GetType().Name + "/" + error.ParamName); }
    }

    private static void StaticFailure(string label, Type? type, Type? target, string? name, bool throwOnFailure)
    {
        try { Missing(label, Delegate.CreateDelegate(type!, target!, name!, false, throwOnFailure)); }
        catch (ArgumentException error) { Console.WriteLine(label + "=" + error.GetType().Name + "/" + error.ParamName); }
    }

    private interface IHandler<T>
    {
        static T Accept(T value) => value;
        int Default(int value) => value + 100;
    }

    private interface IChildHandler : IHandler<int>;

    private interface IAbstractHandler
    {
        static abstract int Handle(int value);
    }

    private class BaseHandlers<T>(int bonus)
    {
        protected int Bonus { get; } = bonus;
        private static int PrivateStatic(int value) => value + 40;
        protected static int ProtectedStatic(int value) => value + 41;
        public static int PublicStatic(int value) => value + 42;
        private int PrivateInstance(int value) => Bonus + value + 50;
        protected virtual int Update(int value) => value + 60;
        protected virtual int Evaluate(int value) => value + 61;
        protected virtual int Review(int value) => value + 62;
        protected virtual int Inspect(int value) => value + 63;
        private int INSPECT(int value) => value + 64;
        protected virtual int Check(int value) => value + 65;
        protected virtual int CHECK(int value) => value + 66;
        protected virtual int Tick(int value) => value + 67;
        protected static T GenericStatic(T value) => value;
        protected T GenericInstance(T value) => value;
        protected static int Collapsed(int value) => value + 110;
        protected static T Collapsed(T value) => value;
    }

    private sealed class Handlers(int bonus) : BaseHandlers<int>(bonus), IChildHandler
    {
        private static int location = 5;
        private static int Award(int value) => value + 10;
        private static string Award(string value) => value;
        private static T Award<T>(T value) => value;
        private static int Case(int value) => value + 20;
        private static int CASE(int value) => value + 30;
        private static int GrÜn(int value) => value + 31;
        private int Score(int value) => Bonus + value;
        protected override int Update(int value) => Bonus + value + 10;
        private int REVIEW(int value) => value + 70;
        protected override int Check(int value) => value + 80;
        private new int Tick(int value) => value + 90;
        private int Mutate(ref int value) => value += Bonus;
        private static void Set(ref int value) => value = 73;
        private static ref int Read() => ref location;
        private static int ClosedStatic(object target, int value) => value;
        private static T GenericOnly<T>(T value) => value;
        private void TakesObject(object value) { }
        private static string ReturnsString() => "gameplay";
        private static int TakesObjectRef(ref object value) => 0;
        private static Result EnumHandler(Result value) => value + 1;
    }

    private struct Counter(int value)
    {
        private int current = value;
        private int Increment(int amount) => current += amount;
    }

    private enum Result { }
}
