#nullable enable
using System.Linq.Expressions;
using System.Reflection;

namespace VmSemantics
{
    public static class ExpressionCases
    {
        private sealed class Token(string value)
        {
            public readonly string Value = value;
            public static bool operator ==(Token? a, Token? b) =>
                ReferenceEquals(a, b) || a is not null && b is not null && a.Value == b.Value;
            public static bool operator !=(Token? a, Token? b) => !(a == b);
            public override bool Equals(object? other) => this == other as Token;
            public override int GetHashCode() => Value.GetHashCode();
        }

        private static int Choose(int value) => value + 1;
        private static int Choose(string value) => value.Length;
        private static T Identity<T>(T value) => value;
        private static int Collision<T>(int value) => value + 10;
        private static int Collision<T>(T value) => 2;
        private static Expression<Func<T, int>> GenericOverload<T>() => x => Collision<T>(x);

        public static int Validate()
        {
            string match = "one";
            Expression<Func<Token, bool>> tree = t => t.Value == match;
            var predicate = tree.Compile();
            if (!predicate(new Token("one")) || predicate(new Token("two")))
            {
                throw new Exception("Initial field comparison failed.");
            }

            match = "two";
            if (!predicate(new Token("two")))
            {
                throw new Exception("The expression copied a captured variable.");
            }

            var a = Expression.Parameter(typeof(Token), "a");
            var b = Expression.Parameter(typeof(Token), "b");
            var equality = Expression.Equal(a, b);
            var reference = Expression.ReferenceEqual(a, b);
            if (equality.Method != typeof(Token).GetMethod("op_Equality") || reference.Method != null ||
                !ReferenceEquals(equality.Left, a))
            {
                throw new Exception("Expression lost its operator or parameter identity.");
            }

            var first = new Token("same");
            var second = new Token("same");
            var equivalent = Expression.Lambda<Func<Token, Token, bool>>(equality, a, b).Compile(true);
            var identical = Expression.Lambda<Func<Token, Token, bool>>(reference, a, b).Compile();
            if (!equivalent(first, second) || identical(first, second) || !identical(first, first))
            {
                throw new Exception("Reference identity disagrees with the equality expression.");
            }

            Expression<Func<int, int>> use = value => Choose(Identity(value));
            var call = (MethodCallExpression)use.Body;
            var inner = (MethodCallExpression)call.Arguments[0];
            var expected = typeof(ExpressionCases).GetMethod(nameof(Choose), BindingFlags.NonPublic | BindingFlags.Static,
                null, [typeof(int)], null);
            if (call.Method != expected || inner.Method.GetGenericArguments()[0] != typeof(int) || use.Compile()(6) != 7)
            {
                throw new Exception("Method call expression lost its overload or constructed generic method.");
            }

            if (GenericOverload<int>().Compile()(4) != 2)
            {
                throw new Exception("Generic closure collapsed distinct overloads into the same method.");
            }

            return 89;
        }
    }
}
