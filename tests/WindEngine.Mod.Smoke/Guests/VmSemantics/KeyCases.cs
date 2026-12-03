#nullable enable
namespace VmSemantics
{
    public static class KeyCases
    {
        private readonly record struct RuleKey(int Group, int Level);

        private sealed class Token(int value) : IEquatable<Token>, IComparable<Token>, IComparable
        {
            private readonly int id = value;
            bool IEquatable<Token>.Equals(Token? other) => other != null && id % 10 == other.id % 10;
            int IComparable<Token>.CompareTo(Token? other) => id - other!.id;
            int IComparable.CompareTo(object? other) => ((Token)other!).id - id;
            public override int GetHashCode() => id % 10;
        }

        private class BaseId(int value)
        {
            private readonly int id = value;
            public override bool Equals(object? other) => other is BaseId key && key.id == id;
            public override int GetHashCode() => id;
        }
        private sealed class DerivedId(int value) : BaseId(value);

        private interface ICode : IEquatable<ICode>, IComparable<ICode> { int Code { get; } }
        private sealed class Entry(int code) : ICode
        {
            public int Code => code;
            public bool Equals(ICode? other) => other != null && Code == other.Code;
            public int CompareTo(ICode? other) => Code - other!.Code;
        }

        public static int Validate()
        {
            var a = new Token(1);
            var b = new Token(11);
            IEqualityComparer<Token> equality = EqualityComparer<Token>.Default;
            if (!ReferenceEquals(equality, EqualityComparer<Token>.Default) || !equality.Equals(a, b) ||
                equality.GetHashCode(a) != equality.GetHashCode(b) || EqualityComparer<object>.Default.Equals(a, b))
            {
                throw new Exception("Default equality did not honor the declared key type.");
            }

            IComparer<Token> order = Comparer<Token>.Default;
            if (order.Compare(a, b) >= 0 || Comparer<object>.Default.Compare(a, b) <= 0 ||
                order.Compare(null, a) >= 0 || Comparer<int?>.Default.Compare(4, null) <= 0)
            {
                throw new Exception("Typed, untyped or nullable comparison failed.");
            }

            if (!EqualityComparer<ICode>.Default.Equals(new Entry(2), new Entry(2)) ||
                            Comparer<ICode>.Default.Compare(new Entry(1), new Entry(2)) >= 0)
            {
                throw new Exception("Inherited comparison interface was not dispatched.");
            }

            var baseId = new BaseId(7);
            var derived = new DerivedId(7);
            var lookup = new Dictionary<BaseId, int> { [derived] = 9 };
            if (!object.Equals(baseId, derived) || !lookup.ContainsKey(baseId) || lookup[baseId] != 9)
            {
                throw new Exception("Inherited equality and hashing lost virtual dispatch.");
            }

            if (HashCode.Combine(a, baseId, "award") != HashCode.Combine(b, derived, "award"))
            {
                throw new Exception("Combined hash ignored a guest GetHashCode override.");
            }

            var keys = new Dictionary<RuleKey, int> { [new RuleKey(3, 4)] = 27 };
            if (keys.ContainsKey(new RuleKey(4, 3)) || keys[new RuleKey(3, 4)] != 27)
            {
                throw new Exception("Compiler-generated record key failed.");
            }

            object boxed = new RuleKey(3, 4);
            var objects = new List<object> { boxed };
            var objectMap = new Dictionary<int, object> { [1] = boxed };
            if (!ReferenceEquals(boxed, objects[0]) || !ReferenceEquals(boxed, objects.ToArray()[0]) ||
                !ReferenceEquals(boxed, objectMap[1]))
            {
                throw new Exception("A reference-typed collection copied its boxed value.");
            }

            return lookup[baseId] + keys[new RuleKey(3, 4)];
        }
    }
}
