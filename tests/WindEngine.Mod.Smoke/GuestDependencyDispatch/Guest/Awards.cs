using DependencyDispatch;
using WindEngine.Mod;

namespace DependencyDispatchGuest
{
    public static class Awards
    {
        [ModCallback("dependency-dispatch")]
        public static int Evaluate(int test) => test switch
        {
            0 => CallStatic<int>(),
            1 => CallStaticGeneric(1),
            2 => CallInstance(new Rules<int>(), 2),
            3 => CallInstanceGeneric(new Rules<int>(), 2),
            4 => CallInterface(new ExplicitRule<string>(), 3),
            5 => CallInterfaceGeneric(new ExplicitRule<string>(), 3),
            6 => CallInterface(new ImplicitRule<string>(), 4),
            7 => CallInterfaceGeneric(new ImplicitRule<string>(), 4),
            8 => CallVirtual(new Container<string>.Rule<int>(), 5),
            9 => CallVirtualGeneric(new Container<string>.Rule<int>(), 5),
            10 => CallStaticPair(6),
            11 => CallStaticGenericPair(6),
            12 => CallProjected(new ProjectedArray<int>(), new[] { 7 }),
            13 => CallProjectedInterface(new ArrayRule<int>(), new[] { 8 }),
            14 => CallVirtualDelegates(new Container<string>.Rule<int>(), 5),
            15 => RemoveDifferentVirtualDelegate<int>(new Container<string>.Rule<int>()),
            16 => CallStaticPointers(1),
            17 => CallPairFirst(new ReorderedRule<int, int>(), 9),
            18 => CallPairSecond(new ReorderedRule<int, int>(), 9),
            _ => throw new ArgumentOutOfRangeException(nameof(test))
        };

        private static int CallStatic<T>() => Scores.Score<T>(1);
        private static int CallStaticGeneric<T>(T value) => Scores.Score<T>(value);
        private static int CallInstance<T>(Rules<T> rules, int value) => rules.Score(value);
        private static int CallInstanceGeneric<T>(Rules<T> rules, T value) => rules.Score(value);
        private static int CallInterface<T>(IRule<T> rules, int value) => rules.Score<int>(value);
        private static int CallInterfaceGeneric<T, U>(IRule<T> rules, U value) => rules.Score<U>(value);
        private static int CallVirtual<T>(VirtualRule<T> rules, int value) => rules.Score<int>(value);
        private static int CallVirtualGeneric<T, U>(VirtualRule<T> rules, U value) => rules.Score<U>(value);
        private static int CallStaticPair<T>(T value) => Scores.Score<T>(6, value);
        private static int CallStaticGenericPair<T>(T value) => Scores.Score<T>(value, 6);
        private static int CallProjected<T>(ProjectedRule<T> rule, T value) => rule.Score(value);
        private static int CallProjectedInterface<T>(IProjectedRule<T> rule, T value) => rule.Score(value);
        private static int CallPairFirst<TFirst, TSecond>(PairRule<TFirst, TSecond> rule, TFirst value) => rule.Score(value);
        private static int CallPairSecond<TFirst, TSecond>(PairRule<TFirst, TSecond> rule, TSecond value) => rule.Score(value);

        private static int CallVirtualDelegates<T>(VirtualRule<int> rules, T value)
        {
            Func<int, int> concrete = rules.Score<T>;
            Func<T, int> generic = rules.Score<T>;
            return concrete(5) + generic(value);
        }

        private static int RemoveDifferentVirtualDelegate<T>(VirtualRule<int> rules)
        {
            Func<int, int> concrete = rules.Score<T>;
            Func<T, int> generic = rules.Score<T>;
            var retained = (Func<int, int>)Delegate.Remove(concrete, generic);
            return retained?.Invoke(5) ?? 0;
        }

        private static unsafe int CallStaticPointers<T>(T value)
        {
            delegate* managed<int, int> concrete = &Scores.Score<T>;
            delegate* managed<T, int> generic = &Scores.Score<T>;
            return concrete(1) + generic(value) + ((nint)concrete != (nint)generic ? 1 : 0);
        }

        private sealed class ProjectedArray<T> : ProjectedRule<T[]>
        {
            public override int Score(T[] value) => 160 + value.Length;
        }

        private sealed class ArrayRule<T> : IArrayRule<T>
        {
            public int Score(T[] values) => 170 + values.Length;
        }

        private sealed class ReorderedRule<TFirst, TSecond> : PairRule<TSecond, TFirst>
        {
            public override int Score(TFirst value) => 200;
            public override int Score(TSecond value) => 210;
        }
    }
}
