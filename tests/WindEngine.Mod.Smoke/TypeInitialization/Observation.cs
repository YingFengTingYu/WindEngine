using System.Runtime.CompilerServices;

public static class Observation
{
    public static void Main() => Run();

    public static void Run()
    {
        Exception first = null;
        for (int i = 0; i < 3; i++)
        {
            try { FailedInitializer.Read(); }
            catch (Exception ex)
            {
                Console.WriteLine("failed: " + (ex is TypeInitializationException) + ", inner=" + ex.InnerException?.Message +
                    ", same=" + ReferenceEquals(first, ex));
                if (i == 0 && ex is TypeInitializationException typed)
                {
                    Console.WriteLine("type=" + typed.TypeName);
                }

                first ??= ex;
            }
        }
        Console.WriteLine("recursive=" + RecursiveInitializer.Read());
        Console.WriteLine("generic success=" + Generic<int>.Value);
        Exception saved = null;
        for (int i = 0; i < 2; i++)
        {
            try { RuntimeHelpers.RunClassConstructor(typeof(Generic<string>).TypeHandle); }
            catch (TypeInitializationException ex)
            {
                Console.WriteLine("generic failed: same=" + ReferenceEquals(saved, ex) +
                    ", guest cause=" + (ex.InnerException is GuestCause) + ", runs=" + Counter.Starts);
                if (i == 0)
                {
                    Console.WriteLine("generic type=" + ex.TypeName);
                }

                saved = ex;
            }
        }
        Console.WriteLine("generic still usable=" + Generic<int>.Value);
        try { Namespaced.Outer.Read(); }
        catch (TypeInitializationException outer) when (Counter.Unwound)
        {
            Console.WriteLine("nested wrapped=" + (outer.InnerException is TypeInitializationException inner && inner.InnerException is GuestCause));
            Console.WriteLine("outer type=" + outer.TypeName);
        }
    }

    internal sealed class GuestCause : Exception { }
    internal static class Counter
    {
        internal static int Starts;
        internal static bool Unwound;
    }
    private static class Generic<T>
    {
        public static readonly int Value;
        static Generic()
        {
            Counter.Starts++;
            if (typeof(T) == typeof(string))
            {
                throw new GuestCause();
            }

            Value = 7;
        }
    }
}

namespace Namespaced
{
    internal static class Outer
    {
        static Outer() { Inner.Read(); }
        public static void Read() { }
        private static class Inner
        {
            static Inner()
            {
                try { throw new Observation.GuestCause(); }
                finally { Observation.Counter.Unwound = true; }
            }
            internal static void Read() { }
        }
    }
}
