namespace DependencyDispatch
{
    public static class Scores
    {
        public static int Score<T>(int value) => 10 + value;
        public static int Score<T>(T value) => 20;

        public static int Score<T>(int value, T other) => 110 + value;
        public static int Score<T>(T value, int other) => 120 + other;
    }

    public class Rules<T>
    {
        public int Score(int value) => 30 + value;
        public int Score(T value) => 40;
    }

    public interface IRule<T>
    {
        int Score<U>(int value);
        int Score<U>(U value);
    }

    public class ExplicitRule<T> : IRule<T>
    {
        int IRule<T>.Score<U>(int value) => 50 + value;
        int IRule<T>.Score<U>(U value) => 60;
    }

    public class ImplicitRule<T> : IRule<T>
    {
        public int Score<U>(int value) => 70 + value;
        public int Score<U>(U value) => 80;
    }

    public class VirtualRule<T>
    {
        public virtual int Score<U>(int value) => 90 + value;
        public virtual int Score<U>(U value) => 100;
    }

    public class Container<T>
    {
        public class Rule<U> : VirtualRule<U>
        {
            public override int Score<V>(int value) => 130 + value;
            public override int Score<V>(V value) => 140;
        }
    }

    public class ProjectedRule<T>
    {
        public virtual int Score(T value) => 150;
    }

    public interface IProjectedRule<T>
    {
        int Score(T value);
    }

    public interface IArrayRule<T> : IProjectedRule<T[]>;

    public class PairRule<TFirst, TSecond>
    {
        public virtual int Score(TFirst value) => 180;
        public virtual int Score(TSecond value) => 190;
    }
}
