using System.Diagnostics;
using System.Reflection;

public static class FrameworkTokenCases
{
    private static Module Linq => typeof(Enumerable).Module;
    private static Module Collections => typeof(SortedSet<>).Module;

    public static void Main(string[] args) => typeof(FrameworkTokenCases).GetMethod(args[0])!.Invoke(null, null);

    public static void TypeReferences()
    {
        const int row = 0x01000002;
        var linq = Linq;
        var network = typeof(System.Net.IPAddress).Module;
        var type = linq.ResolveType(row);
        Console.WriteLine(type.FullName);
        Console.WriteLine(network.ResolveType(row).FullName);
        Console.WriteLine(linq.ResolveMember(row) == type);
        Console.WriteLine(Type.GetTypeFromHandle(linq.ModuleHandle.ResolveTypeHandle(row)) == type);
        Console.WriteLine(type.Module == typeof(object).Module);
        const int nested = 0x01000062;
        var enumerator = linq.ResolveType(nested);
        Console.WriteLine(enumerator == typeof(List<>.Enumerator));
        Console.WriteLine(enumerator.MetadataToken == typeof(List<>.Enumerator).MetadataToken);
        Console.WriteLine(enumerator.Module == typeof(object).Module);
    }

    public static void TypeSpecifications()
    {
        const int row = 0x1b000006;
        var module = Collections;
        Type[] types = [typeof(int), typeof(string)];
        var resolved = module.ResolveType(row, types, null);
        Console.WriteLine(resolved == typeof(KeyValuePair<int, string>));
        Console.WriteLine(module.ResolveMember(row, types, null) == resolved);
        Console.WriteLine(Type.GetTypeFromHandle(module.ModuleHandle.ResolveTypeHandle(row,
            [typeof(int).TypeHandle, typeof(string).TypeHandle], null)) == resolved);
        Console.WriteLine(module.ResolveType(row, [typeof(string), typeof(int)], null) == typeof(KeyValuePair<string, int>));
        Console.WriteLine(Linq.ResolveType(row, types, null) == typeof(int));
        Report(() => module.ResolveType(row));
        Report(() => module.ModuleHandle.ResolveTypeHandle(row));
    }

    public static void MethodReference()
    {
        const int row = 0x0a00002c;
        var module = Linq;
        var method = (MethodInfo)module.ResolveMethod(row)!;
        Console.WriteLine(method.Name + "/" + method.DeclaringType!.FullName + "/" + method.IsGenericMethodDefinition);
        Console.WriteLine(module.ResolveMember(row) == method);
        Console.WriteLine(MethodBase.GetMethodFromHandle(module.ModuleHandle.ResolveMethodHandle(row)) == method);
        Console.WriteLine(method.MetadataToken == typeof(Array).GetMethod(nameof(Array.Empty))!.MetadataToken);
        Report(() => module.ResolveField(row));
    }

    public static void FieldReference()
    {
        const int row = 0x0a00065c;
        var module = Linq;
        var field = module.ResolveField(row)!;
        Console.WriteLine(field.Name + "/" + field.DeclaringType!.FullName + "/" + field.FieldType.FullName);
        Console.WriteLine(module.ResolveMember(row) == field);
        Console.WriteLine(FieldInfo.GetFieldFromHandle(module.ModuleHandle.ResolveFieldHandle(row)) == field);
        Console.WriteLine(field.MetadataToken == typeof(string).GetField(nameof(string.Empty))!.MetadataToken);
        Report(() => module.ResolveMethod(row));
    }

    public static void GenericFieldReference()
    {
        const int row = 0x0a000115;
        var module = Collections;
        Type[] types = [typeof(int), typeof(string)];
        var field = module.ResolveField(row, types, null)!;
        Console.WriteLine(field.Name + "/" + field.FieldType.FullName);
        Console.WriteLine(field.DeclaringType == typeof(ValueTuple<int, string>));
        Console.WriteLine(module.ResolveMember(row, types, null) == field);
        var handle = module.ModuleHandle.ResolveFieldHandle(row, [typeof(int).TypeHandle, typeof(string).TypeHandle], null);
        Console.WriteLine(FieldInfo.GetFieldFromHandle(handle, typeof(ValueTuple<int, string>).TypeHandle) == field);
        Console.WriteLine(module.ResolveField(row, [typeof(string), typeof(int)], null)!.FieldType == typeof(string));
    }

    public static void MethodSpecifications()
    {
        const int memberParent = 0x2b000006;
        const int methodArgument = 0x2b000027;
        const int definitionParent = 0x2b000113;
        var module = Linq;
        var method = (MethodInfo)module.ResolveMethod(memberParent, [typeof(int)], null)!;
        Console.WriteLine(method.Name + "/" + method.GetGenericArguments()[0].FullName);
        Console.WriteLine(module.ResolveMember(memberParent, [typeof(int)], null) == method);
        var handle = module.ModuleHandle.ResolveMethodHandle(memberParent, [typeof(int).TypeHandle], null);
        Console.WriteLine(MethodBase.GetMethodFromHandle(handle) == method);
        Console.WriteLine(((int[])method.Invoke(null, null)!).Length);
        Console.WriteLine(((MethodInfo)module.ResolveMethod(memberParent, [typeof(string)], null)!).GetGenericArguments()[0] == typeof(string));

        var fromMethodArgument = (MethodInfo)module.ResolveMethod(methodArgument, null, [typeof(long)])!;
        Console.WriteLine(fromMethodArgument.GetGenericArguments()[0] == typeof(long[]));
        var fromDefinition = (MethodInfo)module.ResolveMethod(definitionParent, [typeof(string)], null)!;
        Console.WriteLine(fromDefinition.Name + "/" + fromDefinition.DeclaringType!.FullName + "/" + fromDefinition.GetGenericArguments()[0].FullName);
    }

    // The 32-bit 10.0.15 CoreLib places these two array MemberRefs one row earlier.
    // Use the module identity because both Wind players expose the same x64 catalog.
    private static int ArrayGetterToken(Module core) =>
        core.ModuleVersionId == new Guid("4b471e37-0665-4099-820e-e3d840eaf635") ? 0x0a001095 : 0x0a001096;

    public static void ArrayMemberReferences()
    {
        const int setterToken = 0x0a000386;
        var core = typeof(int).Module;
        int getterToken = ArrayGetterToken(core);
        int constructorToken = getterToken + 1;
        var vb = typeof(Microsoft.VisualBasic.Strings).Module;
        var getter = (MethodInfo)core.ResolveMethod(getterToken)!;
        var ctor = (ConstructorInfo)core.ResolveMethod(constructorToken)!;
        var setter = (MethodInfo)vb.ResolveMethod(setterToken)!;
        Console.WriteLine(getter.Name + "/" + ctor.Name + "/" + setter.Name);
        Console.WriteLine(getter.DeclaringType == typeof(int[,]) && setter.DeclaringType == typeof(string[,]));
        Console.WriteLine(getter.Module == core && setter.Module == core);
        Console.WriteLine(getter.MetadataToken + "/" + ctor.MetadataToken + "/" + setter.MetadataToken);
        Console.WriteLine(core.ResolveMember(getterToken) == getter && core.ResolveMember(constructorToken) == ctor);
        Console.WriteLine(vb.ResolveMember(setterToken) == setter);
        Console.WriteLine(typeof(int[,]).GetMethod("Get") == getter && typeof(int[,]).GetConstructor([typeof(int), typeof(int)]) == ctor);
        Console.WriteLine(MethodBase.GetMethodFromHandle(core.ModuleHandle.ResolveMethodHandle(getterToken)) == getter);
        Console.WriteLine(core.ModuleHandle.ResolveMethodHandle(constructorToken) == ctor.MethodHandle);
        Console.WriteLine(vb.ModuleHandle.ResolveMethodHandle(setterToken) == setter.MethodHandle);
        Report(() => MethodBase.GetMethodFromHandle(getter.MethodHandle, typeof(int[]).TypeHandle));
        ReportInvocation(() => ((int[,])ctor.Invoke([2, 3])).Length);
        var values = new int[2, 3];
        values[1, 2] = 17;
        ReportInvocation(() => getter.Invoke(values, [1, 2]));
        string[,] labels = new string[1, 2];
        ReportInvocation(() => setter.Invoke(labels, [0, 1, "set"]));
        Console.WriteLine(labels[0, 1]);
    }

    public static void ArrayMemberReferenceInventory()
    {
        var xml = typeof(System.Xml.XmlDocument).Module;
        // The Xml assembly inserts five MemberRef rows before these methods in 10.0.15.
        int offset = xml.ModuleVersionId == new Guid("9762427d-64e6-4292-9f02-1b651f7e87fd") ? -5 : 0;
        Describe(typeof(Microsoft.VisualBasic.Strings).Module, [0x0a00019a, 0x0a00019b, 0x0a00019d, 0x0a00019e, 0x0a000385, 0x0a000386]);
        var core = typeof(int).Module;
        int getter = ArrayGetterToken(core);
        Describe(core, [getter, getter + 1]);
        Describe(xml, [0x0a000514 + offset, 0x0a000515 + offset, 0x0a00057b + offset, 0x0a00057e + offset, 0x0a00057f + offset]);
        Describe(typeof(System.Text.CodePagesEncodingProvider).Module, [0x0a000086, 0x0a000088]);

        static void Describe(Module module, int[] tokens)
        {
            foreach (int token in tokens)
            {
                var method = module.ResolveMethod(token)!;
                var array = method.DeclaringType!;
                var handle = module.ModuleHandle.ResolveMethodHandle(token);
                var fromHandle = MethodBase.GetMethodFromHandle(handle)!;
                Console.WriteLine(array.GetElementType()!.Name + "/" + array.GetArrayRank() + "/" + method.Name + "/" +
                    (method.MethodHandle == fromHandle.MethodHandle && method == module.ResolveMember(token)));
            }
        }
    }

    public static void FileReference()
    {
        const int row = 0x0a000008;
        var module = typeof(FileVersionInfo).Module;
        var method = module.ResolveMethod(row)!;
        Console.WriteLine(method.Name + "/" + method.DeclaringType!.FullName);
        Console.WriteLine(MethodBase.GetMethodFromHandle(module.ModuleHandle.ResolveMethodHandle(row)) == method);
    }

    public static void SignatureBlobs()
    {
        var linq = Linq;
        DescribeSignature(linq, typeof(Enumerable).GetMethod(nameof(Enumerable.Range))!.MetadataToken);
        DescribeSignature(typeof(string).Module, typeof(string).GetField(nameof(string.Empty))!.MetadataToken);
        DescribeSignature(linq, 0x0a00002c);
        DescribeSignature(linq, 0x0a00065c);
        DescribeSignature(linq, 0x11000001);
        DescribeSignature(typeof(Console).Module, 0x11000001);
        DescribeSignature(linq, 0x1b000006);
        DescribeSignature(linq, 0x2b000006);
        DescribeSignature(linq, 0x17000001);
        DescribeSignature(linq, 0x1700ffff);
        DescribeSignature(linq, 0x11000000);
        DescribeSignature(linq, 0x11000120);
        DescribeSignature(linq, 0x7000017d);
        DescribeSignature(linq, 0x7000031e);
        DescribeSignature(linq, 0x70000324);
        DescribeSignature(linq, 0);
        DescribeSignature(linq, -1);

        // Each result is a writable byte array owned by the guest making the request.
        var signature = linq.ResolveSignature(0x11000001);
        signature[0] = 0;
        Console.WriteLine(linq.ResolveSignature(0x11000001)[0]);
    }

    public static void UserStrings()
    {
        var vb = typeof(Microsoft.VisualBasic.Strings).Module;
        var uri = typeof(Uri).Module;
        DescribeString(vb, 0x70000001);
        DescribeString(typeof(Console).Module, 0x70000001);
        DescribeString(uri, 0x70000027);
        DescribeString(uri, 0x700000d2);
        DescribeString(uri, 0x700004de);
        DescribeString(vb, 0x700017a1);
        DescribeString(Linq, 0x7000017d);
        DescribeString(Linq, 0x7000017e);
        DescribeString(Linq, 0x70000184);
        DescribeString(Linq, 0x7000031e);
        DescribeString(Linq, 0x70000323);
        DescribeString(Linq, 0x70000324);
        DescribeString(Linq, 0x70000000);
        DescribeString(Linq, 0x70ffffff);
        DescribeString(Linq, 0x01000001);
        DescribeString(Linq, 0x01ffffff);
        DescribeString(Linq, 0);
        DescribeString(Linq, -1);
    }

    private static void DescribeSignature(Module module, int token)
    {
        try
        {
            var blob = module.ResolveSignature(token);
            var hex = "";
            foreach (byte value in blob)
            {
                hex += value.ToString("X2");
            }
            Console.WriteLine(hex);
        }
        catch (Exception error)
        {
            Console.WriteLine(error.GetType().Name + "/" + (error as ArgumentException)?.ParamName);
        }
    }

    private static void DescribeString(Module module, int token)
    {
        try
        {
            string value = module.ResolveString(token);
            int checksum = 0;
            foreach (char character in value)
            {
                checksum = unchecked(checksum * 31 + character);
            }
            Console.WriteLine(value.Length + "/" + checksum.ToString("X8"));
        }
        catch (Exception error)
        {
            Console.WriteLine(error.GetType().Name + "/" + (error as ArgumentException)?.ParamName);
        }
    }

    public static void BlockedFileCall()
    {
        const int row = 0x0a000008;
        var module = typeof(FileVersionInfo).Module;
        var method = module.ResolveMethod(row)!;
        Console.WriteLine("resolved=" + method.Name);
        method.Invoke(null, ["unavailable-mod-fixture-file"]);
    }

    private static void Report<T>(Func<T> action)
    {
        try
        {
            action();
            Console.WriteLine("unexpected success");
        }
        catch (Exception error)
        {
            Console.WriteLine(error.GetType().Name + "/" + (error as ArgumentException)?.ParamName);
        }
    }

    private static void ReportInvocation(Func<object?> action)
    {
        try
        {
            Console.WriteLine("ok/" + action());
        }
        catch (TargetInvocationException error)
        {
            Console.WriteLine(error.GetType().Name + "/" + error.InnerException?.GetType().Name);
        }
    }
}
