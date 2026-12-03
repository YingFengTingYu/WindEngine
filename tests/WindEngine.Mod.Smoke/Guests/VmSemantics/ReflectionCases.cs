using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace VmSemantics
{
    public static class ReflectionCases
    {
        private struct Number { public int Value; }

        private class Parent<T>
        {
            public T Stored { get; set; } = default!;
            public int ReadOnlyInChild { get; private set; } = 11;
            public int Award(string message) => message.Length;
            public virtual int Award(int value) => value + 1;
        }

        private sealed class Rule : Parent<Number>
        {
            public Rule() => Score = 7;
            public static int Score { get; private set; }
            public override int Award(int value) => value + 3;
            public int this[int index] { get => Score + index; set => Score = value - index; }
        }

        private sealed class NoDefault { public NoDefault(int value) { } }

        [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 24, Pack = 2)]
        private struct Payload { [FieldOffset(12)] public int AtTwelve; }
        private sealed class MarkerException : Exception;

        private static void CheckDisposedGuard()
        {
            ObjectDisposedException.ThrowIf(false, (Type)null!);
            ObjectDisposedException.ThrowIf(false, (object)null!);
            void Expect(string expected, Action call)
            {
                try { call(); }
                catch (ObjectDisposedException error) when (error.ObjectName == expected) { return; }
                throw new Exception("Unexpected ObjectDisposedException name: " + expected);
            }
            Expect(typeof(Rule).FullName!, () => ObjectDisposedException.ThrowIf(true, new Rule()));
            Expect(typeof(Rule).FullName!, () => ObjectDisposedException.ThrowIf(true, typeof(Rule)));
            Expect("System.RuntimeType", () => ObjectDisposedException.ThrowIf(true, (object)typeof(Rule)));
            Expect("System.Collections.Generic.List`1[[" + typeof(int).AssemblyQualifiedName + "]]",
                () => ObjectDisposedException.ThrowIf(true, typeof(List<int>)));
            Expect("", () => ObjectDisposedException.ThrowIf(true, (Type)null!));
            Expect("", () => ObjectDisposedException.ThrowIf(true, (object)null!));
        }

        private static void CheckPackageMetadata()
        {
            var type = typeof(Payload);
            var layout = type.StructLayoutAttribute!;
            if (layout.Value != LayoutKind.Explicit || layout.Size != 24 || layout.Pack != 2 || layout.CharSet != CharSet.Unicode ||
                type.GetCustomAttribute<StructLayoutAttribute>() != null ||
                type.GetField(nameof(Payload.AtTwelve))!.GetCustomAttribute<FieldOffsetAttribute>()?.Value != 12 ||
                typeof(Payload[]).StructLayoutAttribute != null)
            {
                throw new Exception("Guest ClassLayout and FieldLayout metadata.");
            }

            layout.Pack = 1;
            if (type.StructLayoutAttribute!.Pack != 2)
            {
                throw new Exception("Layout attribute instances must be independent.");
            }

            if (!typeof(Rule).IsSubclassOf(typeof(Parent<Number>)) || typeof(Parent<Number>).IsSubclassOf(typeof(Parent<Number>)) ||
                            typeof(List<int>).IsSubclassOf(typeof(IEnumerable<int>)) || !typeof(DayOfWeek).IsEnum || typeof(int).IsEnum)
            {
                throw new Exception("Class ancestry and type predicates.");
            }

            var cause = new MarkerException();
            var target = new TargetInvocationException("guest error", cause);
            var load = new FileLoadException("bad image", "game.dll", cause);
            if (!ReferenceEquals(target.InnerException, cause) || !ReferenceEquals(load.InnerException, cause) ||
                load.FileName != "game.dll" || load.Message != "bad image")
            {
                throw new Exception("Exception wrappers must preserve the supplied guest exception and filename.");
            }
        }

#pragma warning disable SYSLIB0050 // Existing serializers call this legacy conversion interface.
        private static void CheckFormatterConversion()
        {
            IFormatterConverter converter = new FormatterConverter();
            if ((int)converter.Convert("42", typeof(int)) != 42 || (uint)converter.Convert("23", TypeCode.UInt32) != 23 ||
                converter.ToDecimal("3.25") != 3.25m || converter.ToString(12) != "12")
            {
                throw new Exception("Serialization formatter scalar conversion.");
            }

            try { converter.ToByte(256); }
            catch (OverflowException) { return; }
            throw new Exception("Serialization formatter ignored byte overflow.");
        }
#pragma warning restore SYSLIB0050

        public static int Validate()
        {
            CheckPackageMetadata();
            CheckFormatterConversion();
            CheckDisposedGuard();
            var type = typeof(Rule);
            var rule = (Rule)Activator.CreateInstance(type)!;
            var numberProperty = type.GetProperty(nameof(Rule.Stored))!;
            if (numberProperty.DeclaringType != typeof(Parent<Number>) || numberProperty.PropertyType != typeof(Number))
            {
                throw new Exception("Inherited generic property type");
            }

            numberProperty.SetValue(rule, new Number { Value = 9 });
            object boxed = numberProperty.GetValue(rule)!;
            typeof(Number).GetField(nameof(Number.Value))!.SetValue(boxed, 99);
            if (rule.Stored.Value != 9)
            {
                throw new Exception("Reading a property must box a struct copy.");
            }

            var score = type.GetProperty(nameof(Rule.Score), BindingFlags.Static | BindingFlags.Public)!;
            if (score.GetSetMethod() != null || score.GetSetMethod(true) == null || !score.CanWrite || score.GetAccessors().Length != 1)
            {
                throw new Exception("Private setter visibility");
            }

            score.SetValue(null, 20);
            var inherited = type.GetProperty(nameof(Rule.ReadOnlyInChild))!;
            if (inherited.CanWrite || inherited.SetMethod != null)
            {
                throw new Exception("A private base setter is not inherited.");
            }

            var indexer = type.GetProperty("Item", [typeof(int)])!;
            indexer.SetValue(rule, 31, [2]);
            var getter = indexer.GetGetMethod()!;
            if ((int)getter.Invoke(rule, [3])! != 32)
            {
                throw new Exception("Indexed property accessor");
            }

            if (type.GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance).Length != 1)
            {
                throw new Exception("Declared property enumeration");
            }

            try { type.GetMethod(nameof(Rule.Award)); throw new Exception("Expected an ambiguous lookup."); }
            catch (AmbiguousMatchException) { }
            var inheritedOverload = type.GetMethod(nameof(Rule.Award), [typeof(string)])!;
            var virtualOverload = typeof(Parent<Number>).GetMethod(nameof(Rule.Award), [typeof(int)])!;
            if (type.GetMethod(nameof(Rule.Award), [typeof(Rule)]) != null)
            {
                throw new Exception("Exact signature lookup");
            }

            try { _ = Activator.CreateInstance<NoDefault>(); throw new Exception("Expected a missing constructor."); }
            catch (MissingMethodException) { }
            var zero = Activator.CreateInstance<Number>();
            return (int)inheritedOverload.Invoke(rule, ["abc"])! + (int)virtualOverload.Invoke(rule, [10])!
                + (int)indexer.GetValue(rule, [1])! + rule.Stored.Value + zero.Value;
        }
    }
}
