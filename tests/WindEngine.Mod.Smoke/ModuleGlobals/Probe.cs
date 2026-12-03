using System;
using System.Reflection;
using System.Runtime.CompilerServices;

public static class Probe
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Static;
    private static Module Image => typeof(Marker).Module;

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case "Enumeration": Enumeration(); break;
            case "Binding": Binding(); break;
            case "IdentityAndExecution": IdentityAndExecution(); break;
            case "EmptyModule": EmptyModule(); break;
            case "RvaData": RvaData(); break;
            case "RestrictedInvocation": RestrictedInvocation(); break;
        }
    }

    public static void Enumeration()
    {
        var module = Image;
        Show(module.GetFields());
        Show(module.GetFields(NonPublic));
        Show(module.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        Show(module.GetFields(Public | BindingFlags.DeclaredOnly | BindingFlags.FlattenHierarchy));
        Show(module.GetMethods());
        Show(module.GetMethods(NonPublic));
        Show(module.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        Show(module.GetMethods(Public | BindingFlags.DeclaredOnly | BindingFlags.FlattenHierarchy));
        Console.WriteLine(module.GetField("Count").MetadataToken != typeof(Marker).GetField("Count").MetadataToken);
    }

    public static void Binding()
    {
        var module = Image;
        Console.WriteLine(module.GetField("count") == null);
        Console.WriteLine(module.GetField("count", Public | BindingFlags.IgnoreCase).Name);
        Console.WriteLine(module.GetField("Secret") == null);
        Console.WriteLine(module.GetField("Secret", NonPublic).Name);
        Console.WriteLine(module.GetMethod("TypeOnly") == null);
        Console.WriteLine(module.GetMethod("HiddenMethod") == null);
        Console.WriteLine(module.GetMethod("HiddenMethod", NonPublic, null, CallingConventions.Any, Type.EmptyTypes, null).Name);
        Console.WriteLine(module.GetMethod("Add", new[] { typeof(string) }).GetParameters()[0].ParameterType.Name);
        Console.WriteLine(module.GetMethod("Add", new[] { typeof(short) })?.GetParameters()[0].ParameterType.Name);
        Console.WriteLine(module.GetMethod("Wide", new[] { typeof(int) })?.GetParameters()[0].ParameterType.Name);
        Console.WriteLine(module.GetMethod("AsObject", new[] { typeof(string) })?.Name);
        Console.WriteLine(module.GetMethod("Wide", Public | BindingFlags.ExactBinding, null, CallingConventions.Any, new[] { typeof(int) }, null) == null);
        Console.WriteLine(module.GetMethod("Add", Public, null, CallingConventions.Standard, new[] { typeof(int) }, new ParameterModifier[0]).Name);
        Console.WriteLine(module.GetMethod("Add", Public, null, CallingConventions.VarArgs, new[] { typeof(int) }, null) == null);
        Console.WriteLine(module.GetMethod("Add", Public, null, CallingConventions.HasThis, new[] { typeof(int) }, null) == null);
        Console.WriteLine(module.GetMethod("Variable", Public, null, CallingConventions.VarArgs, new[] { typeof(int) }, null)?.Name);
        Console.WriteLine(module.GetMethod("Variable", Public, null, CallingConventions.Standard, new[] { typeof(int) }, null) == null);
        try { module.GetMethod("Add"); } catch (AmbiguousMatchException) { Console.WriteLine("overloads"); }
        try { module.GetMethod("echo", Public | BindingFlags.IgnoreCase, null, CallingConventions.Any, new[] { typeof(int) }, null); }
        catch (Exception e) { Console.WriteLine(e.GetType().Name); }
        try { module.GetField(null); } catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { module.GetMethod(null); } catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { module.GetMethod("Add", null); } catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { module.GetMethod("Add", new Type[] { null }); } catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
    }

    public static void IdentityAndExecution()
    {
        var module = Image;
        var field = module.GetField("Count");
        var method = module.GetMethod("Add", new[] { typeof(int) });
        var resolvedField = module.ResolveField(field.MetadataToken);
        var resolvedMethod = module.ResolveMethod(method.MetadataToken);
        Console.WriteLine(field.DeclaringType == null);
        Console.WriteLine(field.ReflectedType == null);
        Console.WriteLine(resolvedField.DeclaringType == null);
        Console.WriteLine(method.DeclaringType == null);
        Console.WriteLine(method.ReflectedType == null);
        Console.WriteLine(resolvedMethod.DeclaringType == null);
        Console.WriteLine(field.Module == module && method.Module == module);
        Console.WriteLine(resolvedField.MetadataToken == field.MetadataToken && resolvedMethod.MetadataToken == method.MetadataToken);
        Console.WriteLine(module.ResolveMember(field.MetadataToken).Name + ":" + module.ResolveMember(method.MetadataToken).Name);
        Console.WriteLine(FieldInfo.GetFieldFromHandle(module.ModuleHandle.ResolveFieldHandle(field.MetadataToken)).Name);
        Console.WriteLine(MethodBase.GetMethodFromHandle(module.ModuleHandle.ResolveMethodHandle(method.MetadataToken)).Name);
        Console.WriteLine(field.GetValue(null));
        field.SetValue(null, 40);
        Console.WriteLine(resolvedField.GetValue(null));
        Console.WriteLine(resolvedMethod.Invoke(null, new object[] { 2 }));
        Console.WriteLine(module.GetField("Limit").GetValue(null));
        module.GetField("Secret", NonPublic).SetValue(null, 7);
        var hidden = module.GetMethod("HiddenMethod", NonPublic, null, CallingConventions.Any, Type.EmptyTypes, null);
        Console.WriteLine(hidden.Invoke(null, null));
    }

    public static void EmptyModule()
    {
        var module = typeof(Probe).Module;
        Console.WriteLine(module.GetFields().Length);
        Console.WriteLine(module.GetFields(NonPublic).Length);
        Console.WriteLine(module.GetMethods().Length);
        Console.WriteLine(module.GetMethods(NonPublic).Length);
        Console.WriteLine(module.GetField("anything") == null);
        Console.WriteLine(module.GetMethod("Enumeration") == null);
        Console.WriteLine(module.GetMethod("Enumeration", Type.EmptyTypes) == null);
        try { module.GetField(null); } catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { module.GetMethod("Enumeration", null); } catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        Console.WriteLine(typeof(object).Module.GetFields().Length);
        Console.WriteLine(typeof(object).Module.GetMethods().Length);
    }

    public static void RestrictedInvocation() =>
        Image.GetMethod("Restricted", NonPublic, null, CallingConventions.Any, Type.EmptyTypes, null).Invoke(null, null);

    public static void RvaData()
    {
        var module = Image;
        var field = module.GetField("Counter");
        Console.WriteLine(field.GetValue(null));
        Console.WriteLine(module.ResolveField(field.MetadataToken).GetValue(null));
        Console.WriteLine(module.GetMethod("ReadRva").Invoke(null, null));
        Console.WriteLine(module.GetMethod("ReadRvaAddress").Invoke(null, null));
        Console.WriteLine(module.GetMethod("ReadRvaArray").Invoke(null, null));
        Console.WriteLine(RvaArrayFromHandle(field));
        var readOnly = module.GetField("ReadOnlyCounter");
        Console.WriteLine(readOnly.IsInitOnly && (readOnly.Attributes & FieldAttributes.HasFieldRVA) != 0);
        Console.WriteLine(readOnly.GetValue(null));
    }

    public static void RvaWrites()
    {
        var module = Image;
        var field = module.GetField("Counter");
        var fromToken = module.ResolveField(field.MetadataToken);
        var read = module.GetMethod("ReadRva");
        var readAddress = module.GetMethod("ReadRvaAddress");
        var readArray = module.GetMethod("ReadRvaArray");
        Console.WriteLine(field.GetValue(null));
        field.SetValue(null, 31);
        Console.WriteLine(fromToken.GetValue(null));
        Console.WriteLine(read.Invoke(null, null));
        Console.WriteLine(readAddress.Invoke(null, null));
        Console.WriteLine(readArray.Invoke(null, null));
        module.GetMethod("WriteRva").Invoke(null, new object[] { 37 });
        Console.WriteLine(field.GetValue(null));
        Console.WriteLine(readAddress.Invoke(null, null));
        module.GetMethod("WriteRvaAddress").Invoke(null, new object[] { 41 });
        Console.WriteLine(field.GetValue(null));
        Console.WriteLine(read.Invoke(null, null));
        Console.WriteLine(readArray.Invoke(null, null));
        Console.WriteLine(RvaArrayFromHandle(field));
        var readOnly = module.GetField("ReadOnlyCounter");
        Console.WriteLine(readOnly.GetValue(null));
        try { readOnly.SetValue(null, 0); } catch (FieldAccessException) { Console.WriteLine("read-only"); }
    }

    private static int RvaArrayFromHandle(FieldInfo field)
    {
        var result = new int[1];
        RuntimeHelpers.InitializeArray(result, field.FieldHandle);
        return result[0];
    }

    private static void Show(MemberInfo[] members)
    {
        foreach (var member in members)
            Console.Write(member.Name + " ");
        Console.WriteLine("|");
    }
}
