namespace ForwardedRules
{
    public sealed class Box<T>
    {
        public T Value;
        public static int Uses;
    }

    public static class Catalog
    {
        public sealed class Nested(Box<int> box)
        {
            public Box<int> Open() => box;
        }

        public static Type Identity() => typeof(Box<int>);
        public static Nested Make(int points)
        {
            Box<int>.Uses++;
            return new Nested(new Box<int> { Value = points });
        }
    }
}
