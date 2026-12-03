#nullable enable
using System.Reflection;

namespace VmSemantics
{
    public static class GenericReflectionCases
    {
        private interface IRule<T> { }
        private abstract class Base { }
        private sealed class Rule : Base, IRule<int> { public Rule() { } }
        private sealed class Locked : Base, IRule<int> { private Locked() { } }
        private sealed class Wrong : Base, IRule<long> { }
        private abstract class AbstractRule : Base, IRule<int> { public AbstractRule() { } }
        private sealed class Factory<T> where T : Base, IRule<int>, new() { }
        private sealed class RefOnly<T> where T : class { }
        private sealed class ValueOnly<T> where T : struct { }
        private sealed class Pair<TBase, TChild> where TChild : TBase { }
        [AttributeUsage(AttributeTargets.Class | AttributeTargets.Parameter, Inherited = true)]
        private class Mark : Attribute
        {
            public Mark(Type kind) => Kind = kind;
            public Type Kind { get; }
            public int[] Values { get; set; } = [];
        }
        [Mark(typeof(Rule), Values = [2, 5])]
        private class Marked { }
        private sealed class MarkedChild : Marked { }
        private sealed class Outer<T>
        {
            public sealed class Inner<U> where U : T
            {
                public V Echo<V>(T outer, U inner, V value) where V : struct => value;
                public static Type Identify<V>() => typeof(V);
                public static int Overload<V>(V x) => 1;
                public static int Overload<V>(int x) => 7;
                public static V Replace<V>([Mark(typeof(int))] ref V value, V replacement, out V before)
                {
                    before = value;
                    value = replacement;
                    return value;
                }
                public static void Fail<V>(ref V value, V replacement)
                {
                    value = replacement;
                    throw new InvalidOperationException("inner");
                }
            }
        }

        private static int Rejected(Type definition, params Type[] arguments)
        {
            try { _ = definition.MakeGenericType(arguments); return 0; }
            catch (ArgumentException) { return 1; }
        }

        public static int Validate()
        {
            MetadataDefinitionCases.Validate();
            var open = typeof(Outer<>.Inner<>);
            var closed = open.MakeGenericType(typeof(Base), typeof(Rule));
            var parameters = open.GetGenericArguments();
            if (closed != typeof(Outer<Base>.Inner<Rule>) || closed.GetGenericTypeDefinition() != open
                || open.MakeGenericType(parameters) != open
                || !open.IsGenericTypeDefinition || !closed.IsConstructedGenericType || closed.ContainsGenericParameters
                || parameters.Length != 2 || parameters[1].GenericParameterPosition != 1
                || parameters[1].GetGenericParameterConstraints()[0] != parameters[0]
                || parameters[0] == typeof(Outer<>).GetGenericArguments()[0]
                || closed.GetGenericArguments()[1] != typeof(Rule) || typeof(int).GetGenericArguments().Length != 0)
            {
                throw new Exception("Nested generic type identity.");
            }

            if (typeof(Factory<>).MakeGenericType(typeof(Rule)) != typeof(Factory<Rule>)
                || typeof(ValueOnly<>).MakeGenericType(typeof(int)) != typeof(ValueOnly<int>))
            {
                throw new Exception("Closed type constraints.");
            }
            var own = typeof(Factory<>).GetGenericArguments()[0];
            var partial = typeof(RefOnly<>).MakeGenericType(own);
            if (!partial.ContainsGenericParameters || partial.IsGenericTypeDefinition || partial.GetGenericArguments()[0] != own)
            {
                throw new Exception("Open type construction with constrained parameter.");
            }
            int failures = Rejected(typeof(RefOnly<>), typeof(int)) + Rejected(typeof(ValueOnly<>), typeof(int?))
                + Rejected(typeof(Factory<>), typeof(Wrong)) + Rejected(typeof(Factory<>), typeof(Locked))
                + Rejected(typeof(Factory<>), typeof(AbstractRule)) + Rejected(typeof(Pair<,>), typeof(Rule), typeof(Base))
                + Rejected(open, typeof(int)) + Rejected(typeof(RefOnly<>), [null!]) + Rejected(typeof(RefOnly<>), typeof(void));
            try { _ = closed.MakeGenericType(typeof(int)); }
            catch (InvalidOperationException) { failures++; }
            try { _ = typeof(int).GetGenericTypeDefinition(); }
            catch (InvalidOperationException) { failures++; }

            var echo = closed.GetMethod("Echo")!;
            var bound = echo.MakeGenericMethod(typeof(long));
            if (!echo.IsGenericMethodDefinition || !echo.ContainsGenericParameters || !bound.IsGenericMethod
                || echo.MakeGenericMethod(echo.GetGenericArguments()).IsGenericMethodDefinition
                || bound.IsGenericMethodDefinition || bound.ContainsGenericParameters || bound.GetGenericMethodDefinition() != echo
                || bound.GetGenericArguments()[0] != typeof(long) || bound.ReturnType != typeof(long)
                || bound != echo.MakeGenericMethod(typeof(long)) || bound == echo.MakeGenericMethod(typeof(int))
                || echo.GetGenericArguments()[0] == closed.GetMethod("Identify")!.GetGenericArguments()[0])
            {
                throw new Exception("Generic method definition or identity.");
            }
            object instance = Activator.CreateInstance(closed)!;
            var rule = new Rule();
            var score = (long)bound.Invoke(instance, [rule, rule, 31L])!;
            if ((Type)closed.GetMethod("Identify")!.MakeGenericMethod(typeof(Rule)).Invoke(null, null)! != typeof(Rule))
            {
                throw new Exception("Generic method frame.");
            }
            var overload = closed.GetMethod("Overload", [typeof(int)])!.MakeGenericMethod(typeof(int));
            score += (int)overload.Invoke(null, [2])!;
            try { _ = echo.MakeGenericMethod(typeof(string)); }
            catch (ArgumentException) { failures++; }
            try { _ = echo.MakeGenericMethod(); }
            catch (ArgumentException) { failures++; }
            try { _ = bound.MakeGenericMethod(typeof(int)); }
            catch (InvalidOperationException) { failures++; }
            try { _ = echo.Invoke(instance, [rule, rule, 4L]); }
            catch (InvalidOperationException) { failures++; }
            var openMethod = open.GetMethod("Identify")!.MakeGenericMethod(typeof(int));
            try { _ = openMethod.Invoke(null, null); }
            catch (InvalidOperationException) { failures++; }
            var replace = closed.GetMethod("Replace")!.MakeGenericMethod(typeof(int));
            var replaceArgs = new object?[] { 9, 12, null };
            if ((int)replace.Invoke(null, replaceArgs)! != 12 || (int)replaceArgs[0]! != 12 || (int)replaceArgs[2]! != 9
                || replace.GetParameters()[0].Position != 0 || !replace.GetParameters()[2].IsOut)
            {
                throw new Exception("Reflected ref/out copy-back or parameter metadata.");
            }

            var attribute = replace.GetParameters()[0].GetCustomAttribute<Mark>()!;
            var inherited = typeof(MarkedChild).GetCustomAttribute<Mark>()!;
            if (attribute.Kind != typeof(int) || inherited.Kind != typeof(Rule) || inherited.Values[1] != 5
                || typeof(MarkedChild).GetCustomAttributes(typeof(Mark), false).Length != 0)
            {
                throw new Exception("Guest attributes.");
            }

            var change = new object?[] { 1, 19 };
            try { closed.GetMethod("Fail")!.MakeGenericMethod(typeof(int)).Invoke(null, change); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException && (int)change[0]! == 1) { failures++; }
            return checked((int)score + failures);
        }
    }
}
