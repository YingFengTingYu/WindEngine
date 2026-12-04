using System;
using System.Collections.Generic;
using System.Reflection;

public static unsafe class FunctionPointers
{
    private sealed class Rule<T>
    {
        public delegate* managed<ref T, int> Score;
        public delegate* unmanaged[Cdecl, SuppressGCTransition]<ref T, int> Native { get; set; }
        public volatile int Revision;
        public T State { get; set; } = default!;
        public List<T[]> Slots { get; } = new();
        public delegate* unmanaged[Stdcall]<T, int> Inspect(delegate* unmanaged[Cdecl]<T, int> callback) => null;

        public Rule() { Score = null; Revision = 0; }
    }

    public static void Main(string[] args) => typeof(FunctionPointers).GetMethod(args[0])!.Invoke(null, null);

    public static void Shapes()
    {
        Type t = typeof(delegate*<ref int, long>);
        Console.WriteLine(t.IsFunctionPointer);
        Console.WriteLine(t.IsUnmanagedFunctionPointer);
        Console.WriteLine(t.IsPointer);
        Console.WriteLine(t.HasElementType);
        Console.WriteLine(t.GetElementType() == null);
        Console.WriteLine(t.Name.Length);
        Console.WriteLine(t.FullName == null);
        Console.WriteLine(t.AssemblyQualifiedName == null);
        Console.WriteLine(t.Namespace == null);
        Console.WriteLine(t.ToString());
        Console.WriteLine(t.GetFunctionPointerReturnType() == typeof(long));
        Type[] first = t.GetFunctionPointerParameterTypes();
        Console.WriteLine(first.Length);
        Console.WriteLine(first[0] == typeof(int).MakeByRefType());
        first[0] = typeof(byte);
        Console.WriteLine(t.GetFunctionPointerParameterTypes()[0] == typeof(int).MakeByRefType());
        Console.WriteLine(typeof(delegate*<void>).GetFunctionPointerParameterTypes().Length);
        Console.WriteLine(typeof(delegate*<void>).GetFunctionPointerReturnType() == typeof(void));
        Type array = typeof(delegate*<void>[]);
        Console.WriteLine(array.Name);
        Console.WriteLine(array.FullName ?? "<null>");
        Console.WriteLine(array.AssemblyQualifiedName ?? "<null>");
        Console.WriteLine(array.HasElementType && array.GetElementType() == typeof(delegate*<void>));
    }

    public static void Conventions()
    {
        Type managed = typeof(delegate*<int, int>);
        Type cdecl = typeof(delegate* unmanaged[Cdecl]<int, int>);
        Type stdcall = typeof(delegate* unmanaged[Stdcall]<int, int>);
        Type multi = typeof(delegate* unmanaged[Cdecl, SuppressGCTransition]<int, int>);
        foreach (Type t in new[] { managed, cdecl, stdcall, multi })
        {
            Console.WriteLine(t.IsUnmanagedFunctionPointer);
            Console.WriteLine(t.GetFunctionPointerCallingConventions().Length);
        }
        Console.WriteLine(cdecl == stdcall);
        Console.WriteLine(cdecl == multi);
        Console.WriteLine(cdecl == managed);
        Console.WriteLine(ReferenceEquals(cdecl, stdcall));
        Console.WriteLine(cdecl.IsAssignableFrom(stdcall));
        Console.WriteLine(multi.IsAssignableTo(cdecl));
        Console.WriteLine(managed.IsAssignableFrom(cdecl));
    }

    public static void ClosedSignatures()
    {
        Type open = typeof(Rule<>).GetField("Score")!.FieldType;
        Type closed = typeof(Rule<long>).GetField("Score")!.FieldType;
        Console.WriteLine(open.ContainsGenericParameters);
        Console.WriteLine(closed.ContainsGenericParameters);
        Console.WriteLine(open.GetFunctionPointerParameterTypes()[0].GetElementType() == typeof(Rule<>).GetGenericArguments()[0]);
        Console.WriteLine(closed == typeof(delegate*<ref long, int>));
        Console.WriteLine(closed.GetFunctionPointerParameterTypes()[0] == typeof(long).MakeByRefType());
        Type nested = typeof(delegate*<delegate*<int, long>, void>);
        Type child = nested.GetFunctionPointerParameterTypes()[0];
        Console.WriteLine(child.IsFunctionPointer);
        Console.WriteLine(child.GetFunctionPointerReturnType() == typeof(long));
        Console.WriteLine(child.GetFunctionPointerParameterTypes()[0] == typeof(int));
        Console.WriteLine(nested.ToString());
    }

    public static void OrdinaryTypes()
    {
        foreach (Type type in new[] { typeof(int), typeof(int*), typeof(int[]), typeof(Func<int>), typeof(void) })
        {
            Console.WriteLine(type.IsFunctionPointer || type.IsUnmanagedFunctionPointer);
            try { type.GetFunctionPointerParameterTypes(); } catch (InvalidOperationException) { Console.WriteLine("parameters"); }
            try { type.GetFunctionPointerReturnType(); } catch (InvalidOperationException) { Console.WriteLine("return"); }
            try { type.GetFunctionPointerCallingConventions(); } catch (InvalidOperationException) { Console.WriteLine("conventions"); }
        }
    }

    public static void ModifiedSignatures()
    {
        var owner = typeof(Rule<long>);
        var property = owner.GetProperty("Native")!;
        var method = owner.GetMethod("Inspect")!;
        var parameter = method.GetParameters()[0];
        var field = owner.GetField("Revision")!;
        foreach (Type type in new[] { property.GetModifiedPropertyType(), parameter.GetModifiedParameterType(), method.ReturnParameter.GetModifiedParameterType() })
        {
            Console.WriteLine(type.IsFunctionPointer);
            Console.WriteLine(type.IsUnmanagedFunctionPointer);
            foreach (Type convention in type.GetFunctionPointerCallingConventions()) Console.WriteLine(convention.Name);
            Console.WriteLine(type.UnderlyingSystemType.GetFunctionPointerCallingConventions().Length);
            Console.WriteLine(type.GetFunctionPointerReturnType().UnderlyingSystemType == typeof(int));
            Console.WriteLine(type.GetFunctionPointerParameterTypes()[0].UnderlyingSystemType.ToString());
        }
        Type value = field.GetModifiedFieldType();
        Console.WriteLine(value.UnderlyingSystemType == typeof(int));
        Console.WriteLine(value.GetRequiredCustomModifiers()[0].Name);
        Console.WriteLine(value.GetOptionalCustomModifiers().Length);
    }

    public static void ModifiedIdentity()
    {
        PropertyInfo property = typeof(Rule<long>).GetProperty("Native")!;
        Type first = property.GetModifiedPropertyType();
        Type second = property.GetModifiedPropertyType();
        Console.WriteLine(first.GetType().FullName);
        Console.WriteLine(first is TypeInfo);
        Console.WriteLine(ReferenceEquals(first, second));
        Console.WriteLine(first == first.UnderlyingSystemType);
        Console.WriteLine(first.UnderlyingSystemType.Equals(first));
        Console.WriteLine(ReferenceEquals(first, first.UnderlyingSystemType));
        Console.WriteLine(ReferenceEquals(first.GetFunctionPointerReturnType(), first.GetFunctionPointerReturnType()));
        var args = first.GetFunctionPointerParameterTypes();
        Type child = args[0];
        args[0] = typeof(int);
        Console.WriteLine(ReferenceEquals(first.GetFunctionPointerParameterTypes()[0], child));
        Console.WriteLine(ReferenceEquals(child.GetElementType(), child.GetElementType()));
        Console.WriteLine(child.GetElementType()!.UnderlyingSystemType == typeof(long));
        Console.WriteLine(first.GetFunctionPointerReturnType().GetOptionalCustomModifiers().Length);
        try { Console.WriteLine(first == second); } catch (NotSupportedException) { Console.WriteLine("equality"); }
        try { Console.WriteLine(first.Equals(second)); } catch (NotSupportedException) { Console.WriteLine("equals"); }
        try { Console.WriteLine(first.GetHashCode()); } catch (NotSupportedException) { Console.WriteLine("hash"); }
        try { Console.WriteLine(first.MetadataToken); } catch (NotSupportedException) { Console.WriteLine("token"); }
        try { Console.WriteLine(first.TypeHandle.Value == 0); } catch (NotSupportedException) { Console.WriteLine("handle"); }
    }

    public static void ModifiedGenericChildren()
    {
        Type type = typeof(Rule<long>).GetProperty("Slots")!.GetModifiedPropertyType();
        Type child = type.GetGenericArguments()[0];
        Console.WriteLine(type.GetType().FullName);
        Console.WriteLine(child.GetType().FullName);
        Console.WriteLine(child.GetElementType()!.GetType().FullName);
        Console.WriteLine(ReferenceEquals(child, type.GetGenericArguments()[0]));
        Console.WriteLine(child.GetElementType()!.UnderlyingSystemType == typeof(long));
        Type substituted = typeof(Rule<int[]>).GetProperty("State")!.GetModifiedPropertyType();
        Console.WriteLine(substituted.GetElementType()!.UnderlyingSystemType == typeof(int));
        try { Console.WriteLine(type.GetFields().Length); } catch (NotSupportedException) { Console.WriteLine("fields"); }
        try { Console.WriteLine(type.BaseType == null); } catch (NotSupportedException) { Console.WriteLine("base"); }
    }

    public static void FrameworkSignatures()
    {
        var length = typeof(string).GetProperty("Length")!.GetModifiedPropertyType();
        var empty = typeof(string).GetField("Empty")!.GetModifiedFieldType();
        var returnParameter = typeof(IDisposable).GetMethod("Dispose")!.ReturnParameter;
        Console.WriteLine(length.UnderlyingSystemType == typeof(int));
        Console.WriteLine(empty.UnderlyingSystemType == typeof(string));
        Console.WriteLine(returnParameter.GetModifiedParameterType().UnderlyingSystemType == typeof(void));
        Console.WriteLine(length.GetRequiredCustomModifiers().Length);
        Console.WriteLine(typeof(int).GetRequiredCustomModifiers().Length);
        Type pointer = typeof(delegate*<void>);
        Console.WriteLine(ReferenceEquals(pointer.GetFunctionPointerCallingConventions(), pointer.GetFunctionPointerCallingConventions()));
        Console.WriteLine(ReferenceEquals(pointer.GetFunctionPointerParameterTypes(), pointer.GetFunctionPointerParameterTypes()));
        Console.WriteLine(ReferenceEquals(length.GetRequiredCustomModifiers(), length.GetRequiredCustomModifiers()));
        Console.WriteLine(ReferenceEquals(typeof(int).GetRequiredCustomModifiers(), typeof(int).GetOptionalCustomModifiers()));
        var field = typeof(string).GetField("Empty")!;
        var property = typeof(string).GetProperty("Length")!;
        Console.WriteLine(ReferenceEquals(field.GetRequiredCustomModifiers(), field.GetRequiredCustomModifiers()));
        Console.WriteLine(ReferenceEquals(property.GetOptionalCustomModifiers(), property.GetOptionalCustomModifiers()));
        Console.WriteLine(ReferenceEquals(returnParameter.GetRequiredCustomModifiers(), returnParameter.GetRequiredCustomModifiers()));
    }

    public static void InvokeScore()
    {
        var rule = new Rule<long> { Score = &Award };
        var type = rule.GetType().GetField("Score")!.FieldType;
        if (!type.IsFunctionPointer || type.IsUnmanagedFunctionPointer ||
            type.GetFunctionPointerReturnType() != typeof(int) || type.GetFunctionPointerParameterTypes()[0] != typeof(long).MakeByRefType())
            throw new InvalidOperationException("The score callback signature does not match.");
        long balance = 41;
        Console.WriteLine(rule.Score(ref balance));
        Console.WriteLine(rule.Score(ref balance));
        Console.WriteLine(balance);
    }

    private static int Award(ref long balance) => checked((int)(balance += 7));
}
