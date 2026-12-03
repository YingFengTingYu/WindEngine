#nullable enable
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace VmSemantics
{
    internal static class MetadataDefinitionCases
    {
        private class Model<T>
        {
            public Model(T item) => Field = item;
            public T Field;
            public T Property => Field;
            public event Action<T> Changed { add { } remove { } }
            public TResult Map<TResult>(T value, TResult result) => result;
            public virtual T Read() => Field;
            private T Hidden() => Field;
            public class Nested<TItem> { }
        }

        private sealed class TextModel() : Model<string>("initial")
        {
            public override string Read() => "overridden";
            public new event Action<string> Changed { add { } remove { } }
        }

        private sealed class UnrecognizedMember : MemberInfo
        {
            public override MemberTypes MemberType => MemberTypes.Method;
            public override string Name => "Map";
            public override Type DeclaringType => typeof(Model<int>);
            public override Type ReflectedType => DeclaringType;
            public override Module Module => throw new NotSupportedException();
            public override int MetadataToken => throw new NotSupportedException();
            public override object[] GetCustomAttributes(bool inherit) => [];
            public override object[] GetCustomAttributes(Type attributeType, bool inherit) => [];
            public override bool IsDefined(Type attributeType, bool inherit) => false;
        }

        internal static void Validate()
        {
            var open = typeof(Model<>);
            var closed = typeof(Model<string>);
            var child = typeof(TextModel);
            var input = typeof(Model<int>).GetMethod("Map")!.MakeGenericMethod(typeof(long));
            var projected = (MethodInfo)child.GetMemberWithSameMetadataDefinitionAs(input);
            if (!projected.IsGenericMethodDefinition || projected.DeclaringType != closed || projected.ReflectedType != child ||
                !projected.HasSameMetadataDefinitionAs(input) || !open.HasSameMetadataDefinitionAs(closed) ||
                projected.HasSameMetadataDefinitionAs(open.GetMethod("Read")!) ||
                (int)projected.MakeGenericMethod(typeof(int)).Invoke(new TextModel(), ["sample", 42])! != 42)
            {
                throw new Exception("Generic metadata definitions and inherited methods.");
            }

            var field = (FieldInfo)child.GetMemberWithSameMetadataDefinitionAs(open.GetField("Field")!);
            var property = (PropertyInfo)child.GetMemberWithSameMetadataDefinitionAs(open.GetProperty("Property")!);
            var @event = (EventInfo)child.GetMemberWithSameMetadataDefinitionAs(open.GetEvent("Changed")!);
            var ctor = (ConstructorInfo)child.GetMemberWithSameMetadataDefinitionAs(open.GetConstructors()[0]);
            var nested = child.GetMemberWithSameMetadataDefinitionAs(typeof(Model<int>.Nested<long>));
            var hidden = open.GetMethod("Hidden", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var overridden = child.GetMemberWithSameMetadataDefinitionAs(open.GetMethod("Read")!);
            var instance = new TextModel();
            field.SetValue(instance, "updated");
            if (field.FieldType != typeof(string) || !field.HasSameMetadataDefinitionAs(open.GetField("Field")!) ||
                property.ReflectedType != child || (string)property.GetValue(instance)! != "updated" ||
                @event.EventHandlerType != typeof(Action<string>) || @event.ReflectedType != closed ||
                @event.HasSameMetadataDefinitionAs(child.GetEvent("Changed")!) ||
                ctor.ReflectedType != closed || ctor.GetParameters()[0].ParameterType != typeof(string) ||
                hidden.HasSameMetadataDefinitionAs(field) || child.GetMemberWithSameMetadataDefinitionAs(hidden).ReflectedType != closed ||
                overridden.ReflectedType != closed || !overridden.HasSameMetadataDefinitionAs(open.GetMethod("Read")!) ||
                nested != typeof(Model<>.Nested<>))
            {
                throw new Exception("Member categories and declaring types.");
            }

            ValidateFramework();
            ValidateSynthetic();
            ValidateInvalidLookup(child, projected);
        }

        private static void ValidateFramework()
        {
            var add = typeof(List<>).GetMethod("Add")!;
            var textAdd = (MethodInfo)typeof(List<string>).GetMemberWithSameMetadataDefinitionAs(add);
            var ticks = typeof(TimeSpan).GetProperty("Ticks")!;
            var ticksCopy = (PropertyInfo)typeof(TimeSpan).GetMemberWithSameMetadataDefinitionAs(ticks);
            var guidCtor = typeof(Guid).GetConstructor([typeof(string)])!;
            var guidCtorCopy = typeof(Guid).GetMemberWithSameMetadataDefinitionAs(guidCtor);
            var max = typeof(int).GetField("MaxValue")!;
            var maxCopy = (FieldInfo)typeof(int).GetMemberWithSameMetadataDefinitionAs(max);
            var interrupt = typeof(Console).GetEvent("CancelKeyPress")!;
            var interruptCopy = (EventInfo)typeof(Console).GetMemberWithSameMetadataDefinitionAs(interrupt);
            if (!textAdd.HasSameMetadataDefinitionAs(add) || textAdd.GetParameters()[0].ParameterType != typeof(string) ||
                !ticksCopy.HasSameMetadataDefinitionAs(ticks) || ticksCopy.HasSameMetadataDefinitionAs(ticks.GetGetMethod()!) ||
                (long)ticksCopy.GetValue(new TimeSpan(25))! != 25 || !guidCtorCopy.HasSameMetadataDefinitionAs(guidCtor) ||
                !max.HasSameMetadataDefinitionAs(maxCopy) || (int)maxCopy.GetValue(null)! != int.MaxValue ||
                !interrupt.HasSameMetadataDefinitionAs(interruptCopy) || interruptCopy.EventHandlerType != typeof(ConsoleCancelEventHandler) ||
                !typeof(List<string>).HasSameMetadataDefinitionAs(typeof(List<>)))
            {
                throw new Exception("Framework metadata definitions.");
            }
        }

        private static void ValidateSynthetic()
        {
            var intGet = typeof(int[]).GetMethod("Get")!;
            var stringSet = typeof(string[]).GetMethod("Set")!;
            var stringGet = (MethodInfo)typeof(string[]).GetMemberWithSameMetadataDefinitionAs(intGet);
            if (!intGet.HasSameMetadataDefinitionAs(stringSet) || stringGet.ReturnType != typeof(string) ||
                intGet.HasSameMetadataDefinitionAs(typeof(Model<int>[]).GetMethod("Get")!) ||
                intGet.HasSameMetadataDefinitionAs(typeof(int[]).GetConstructors()[0]) ||
                !typeof(int[]).HasSameMetadataDefinitionAs(typeof(string).MakeByRefType()) ||
                typeof(int[]).HasSameMetadataDefinitionAs(typeof(Model<int>[])))
            {
                throw new Exception("Synthesized array metadata definitions.");
            }
        }

        private static void ValidateInvalidLookup(Type child, MethodInfo projected)
        {
            var failures = 0;
            var unknown = (MemberInfo)RuntimeHelpers.GetUninitializedObject(typeof(UnrecognizedMember));
            if (projected.HasSameMetadataDefinitionAs(unknown))
            {
                throw new Exception("A custom MemberInfo matched a runtime definition.");
            }
            try { _ = child.GetMemberWithSameMetadataDefinitionAs(unknown); }
            catch (ArgumentException) { failures++; }
            try { _ = unknown.HasSameMetadataDefinitionAs(projected); }
            catch (NotImplementedException) { failures++; }
            try { _ = projected.HasSameMetadataDefinitionAs(null!); }
            catch (ArgumentNullException) { failures++; }
            try { _ = child.GetMemberWithSameMetadataDefinitionAs(null!); }
            catch (ArgumentNullException) { failures++; }
            try { _ = typeof(string).GetMemberWithSameMetadataDefinitionAs(projected); }
            catch (ArgumentException) { failures++; }
            try { _ = child.GetMemberWithSameMetadataDefinitionAs(child); }
            catch (ArgumentException) { failures++; }
            if (failures != 6)
            {
                throw new Exception("Invalid metadata definition lookup.");
            }
        }
    }
}
