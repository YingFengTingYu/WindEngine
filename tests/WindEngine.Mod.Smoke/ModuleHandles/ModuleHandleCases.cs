using System.Reflection;

public static class ModuleHandleCases
{
    public static int Balance = 13;
    public const int Constant = 4;

    public static void Main(string[] args) => typeof(ModuleHandleCases).GetMethod(args[0])!.Invoke(null, null);

    public static int Award(int points) => Balance + points;

    public static void Aliases()
    {
        var type = typeof(ModuleHandleCases);
        var method = type.GetMethod(nameof(Award))!;
        var field = type.GetField(nameof(Balance))!;
        var module = type.Module.ModuleHandle;

        var restoredType = Type.GetTypeFromHandle(module.GetRuntimeTypeHandleFromMetadataToken(type.MetadataToken));
        var restoredMethod = MethodBase.GetMethodFromHandle(module.GetRuntimeMethodHandleFromMetadataToken(method.MetadataToken));
        var restoredField = FieldInfo.GetFieldFromHandle(module.GetRuntimeFieldHandleFromMetadataToken(field.MetadataToken));
        var callback = (Func<int, int>)((MethodInfo)restoredMethod!).CreateDelegate(typeof(Func<int, int>));
        Console.WriteLine($"{restoredType!.Name}/{restoredMethod.Name}/{callback(7)}/{restoredField.GetValue(null)}");
        Console.WriteLine(module.ResolveTypeHandle(type.MetadataToken, null, []).Equals(type.TypeHandle));
        Console.WriteLine(module.ResolveMethodHandle(method.MetadataToken, [], null).Equals(method.MethodHandle));
        Console.WriteLine(module.ResolveFieldHandle(field.MetadataToken, [], []).Equals(field.FieldHandle));
    }

    public static void ModuleScope()
    {
        var local = typeof(ModuleHandleCases);
        var foreign = typeof(ForeignScope);
        var localModule = local.Module.ModuleHandle;
        var foreignModule = foreign.Module.ModuleHandle;
        int typeToken = foreign.MetadataToken;
        int fieldToken = foreign.GetField(nameof(ForeignScope.Balance))!.MetadataToken;
        int methodToken = foreign.GetMethod(nameof(ForeignScope.Award))!.MetadataToken;
        if (typeToken != local.MetadataToken || fieldToken != local.GetField(nameof(Balance))!.MetadataToken ||
            methodToken != local.GetMethod(nameof(Main))!.MetadataToken)
        {
            throw new InvalidOperationException("The fixture needs matching metadata rows in both modules.");
        }

        Console.WriteLine(localModule.Equals(local.GetMethod(nameof(Award))!.Module.ModuleHandle));
        Console.WriteLine(localModule != foreignModule);
        Console.WriteLine(localModule == local.Assembly.ManifestModule.ModuleHandle);
        Console.WriteLine(Type.GetTypeFromHandle(localModule.ResolveTypeHandle(typeToken))!.Name);
        Console.WriteLine(Type.GetTypeFromHandle(foreignModule.ResolveTypeHandle(typeToken))!.Name);
        Console.WriteLine(MethodBase.GetMethodFromHandle(localModule.ResolveMethodHandle(methodToken))!.Name);
        Console.WriteLine(MethodBase.GetMethodFromHandle(foreignModule.ResolveMethodHandle(methodToken))!.Name);
        Console.WriteLine(FieldInfo.GetFieldFromHandle(localModule.ResolveFieldHandle(fieldToken)).GetValue(null));
        Console.WriteLine(FieldInfo.GetFieldFromHandle(foreignModule.ResolveFieldHandle(fieldToken)).GetValue(null));

        int externalField = ReadToken(typeof(ModuleHandleCases), nameof(ReadForeign), 0x7e, 0x0a);
        var referenced = FieldInfo.GetFieldFromHandle(localModule.ResolveFieldHandle(externalField));
        Console.WriteLine($"{referenced.DeclaringType!.Name}/{referenced.GetValue(null)}");
    }

    public static void ClosedGenerics()
    {
        var module = typeof(ModuleHandleCases).Module.ModuleHandle;
        var owner = typeof(Inventory<int>);
        RuntimeTypeHandle[] types = [typeof(int).TypeHandle];
        RuntimeTypeHandle[] methods = [typeof(string).TypeHandle];
        int typeSpec = ReadToken(typeof(TokenSites<>), nameof(TokenSites<int>.Shape), 0xd0, 0x1b);
        int methodSpec = ReadToken(typeof(TokenSites<>), nameof(TokenSites<int>.Choose), 0x28, 0x2b);
        int fieldRef = ReadToken(typeof(TokenSites<>), nameof(TokenSites<int>.ReadBalance), 0x7e, 0x0a);

        var type = Type.GetTypeFromHandle(module.ResolveTypeHandle(typeSpec, types, methods))!;
        var method = (MethodInfo)MethodBase.GetMethodFromHandle(module.ResolveMethodHandle(methodSpec, types, methods), owner.TypeHandle)!;
        var field = FieldInfo.GetFieldFromHandle(module.ResolveFieldHandle(fieldRef, types, null), owner.TypeHandle);
        var arguments = type.GetGenericArguments();
        Console.WriteLine($"{arguments[0].Name}/{arguments[1].Name}/{type == typeof(ShapeOf<int, string>)}");
        Console.WriteLine($"{method.DeclaringType!.GetGenericArguments()[0].Name}/{method.GetGenericArguments()[0].Name}/{method.Invoke(null, [7, "coins"])}");
        field.SetValue(null, 31);
        Console.WriteLine($"{field.FieldType.Name}/{field.GetValue(null)}/{Inventory<int>.Balance}/{Inventory<long>.Balance}");
        Console.WriteLine(field.FieldHandle == owner.GetField(nameof(Balance))!.FieldHandle);
    }

    public static void HandleIdentity()
    {
        var first = typeof(Inventory<int>).GetMethod(nameof(Inventory<int>.Map))!.MakeGenericMethod(typeof(string));
        var inherited = typeof(BonusInventory).GetMethod(nameof(Inventory<int>.Map))!.MakeGenericMethod(typeof(string));
        var different = first.GetGenericMethodDefinition().MakeGenericMethod(typeof(object));
        var firstHandle = first.MethodHandle;
        var cache = new Dictionary<RuntimeMethodHandle, int> { [firstHandle] = 19 };
        Console.WriteLine(firstHandle == inherited.MethodHandle && firstHandle != different.MethodHandle);
        Console.WriteLine(firstHandle.Equals((object)inherited.MethodHandle) && !firstHandle.Equals((object)7));
        Console.WriteLine(cache[inherited.MethodHandle]);
        Console.WriteLine(firstHandle.GetHashCode() == inherited.MethodHandle.GetHashCode());
        var reflected = MethodBase.GetMethodFromHandle(firstHandle, typeof(BonusInventory).TypeHandle)!;
        Console.WriteLine($"{reflected.DeclaringType!.GetGenericArguments()[0].Name}/{reflected.ReflectedType!.Name}");

        var left = typeof(Inventory<string>).GetField(nameof(Inventory<int>.Item))!.FieldHandle;
        var right = typeof(Inventory<object>).GetField(nameof(Inventory<int>.Item))!.FieldHandle;
        var distinct = typeof(Inventory<int>).GetField(nameof(Inventory<int>.Item))!.FieldHandle;
        Console.WriteLine(left == right && left != distinct && left.Equals((object)right));
        Console.WriteLine(left.GetHashCode() == right.GetHashCode());
        Console.WriteLine(FieldInfo.GetFieldFromHandle(left, typeof(Inventory<object>).TypeHandle).FieldType.Name);

        var type = typeof(Inventory<int>).TypeHandle;
        Console.WriteLine(type == (object)typeof(Inventory<int>).TypeHandle && (object)"coins" != type && type != (object?)null);
        Console.WriteLine(((object)type).Equals(typeof(Inventory<int>).TypeHandle));
        Console.WriteLine(default(RuntimeFieldHandle) == default && default(RuntimeMethodHandle) == default &&
            default(RuntimeTypeHandle).Equals(default(RuntimeTypeHandle)) && default(ModuleHandle) == ModuleHandle.EmptyHandle);
    }

    public static void InvalidTokens()
    {
        var type = typeof(ModuleHandleCases);
        var module = type.Module.ModuleHandle;
        int field = type.GetField(nameof(Balance))!.MetadataToken;
        int method = type.GetMethod(nameof(Award))!.MetadataToken;
        int literal = type.GetField(nameof(Constant))!.MetadataToken;
        int spec = ReadToken(typeof(TokenSites<>), nameof(TokenSites<int>.Shape), 0xd0, 0x1b);

        Report(() => default(ModuleHandle).ResolveTypeHandle(type.MetadataToken));
        Report(() => module.ResolveTypeHandle(0));
        Report(() => module.GetRuntimeMethodHandleFromMetadataToken(unchecked((int)0xffffffff)));
        Report(() => module.ResolveFieldHandle(0x04ffffff));
        Report(() => module.ResolveTypeHandle(method));
        Report(() => module.ResolveMethodHandle(field));
        Report(() => module.ResolveFieldHandle(type.MetadataToken));
        Report(() => module.ResolveFieldHandle(literal));
        Report(() => type.GetField(nameof(Constant))!.FieldHandle);
        Report(() => module.ResolveTypeHandle(spec, [typeof(int).TypeHandle], null));
        Report(() => module.ResolveTypeHandle(spec, [default], [typeof(string).TypeHandle]));
        Console.WriteLine(Type.GetTypeFromHandle(module.ResolveTypeHandle(type.MetadataToken, [default], [default]))!.Name);
        Report(() => FieldInfo.GetFieldFromHandle(default));
        Report(() => MethodBase.GetMethodFromHandle(default));
        Report(() => FieldInfo.GetFieldFromHandle(typeof(Inventory<int>).GetField(nameof(Balance))!.FieldHandle));
        Report(() => FieldInfo.GetFieldFromHandle(typeof(Inventory<int>).GetField(nameof(Balance))!.FieldHandle, typeof(Inventory<string>).TypeHandle));
        Report(() => MethodBase.GetMethodFromHandle(typeof(Inventory<int>).GetMethod(nameof(Inventory<int>.Map))!.MethodHandle));
        Report(() => MethodBase.GetMethodFromHandle(typeof(Inventory<int>).GetMethod(nameof(Inventory<int>.Map))!.MethodHandle, typeof(string).TypeHandle));
    }

    public static void FrameworkModuleTokens()
    {
        var type = typeof(string);
        var module = type.Module;
        var assembly = type.Assembly;
        var method = type.GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;
        var field = type.GetField(nameof(string.Empty))!;
        var handle = module.ModuleHandle;
        Console.WriteLine($"{module.Name}/{module.ScopeName}/{assembly.GetName().Name}");
        Console.WriteLine(ReferenceEquals(module, assembly.ManifestModule) && ReferenceEquals(module.Assembly, assembly));
        Console.WriteLine(ReferenceEquals(module, method.Module) && ReferenceEquals(module, field.Module));
        Console.WriteLine(module.ModuleVersionId == typeof(object).Module.ModuleVersionId && handle != typeof(Uri).Module.ModuleHandle);

        var resolved = module.ResolveMethod(method.MetadataToken)!;
        var fromHandle = MethodBase.GetMethodFromHandle(handle.ResolveMethodHandle(method.MetadataToken))!;
        var restoredField = FieldInfo.GetFieldFromHandle(handle.ResolveFieldHandle(field.MetadataToken));
        Console.WriteLine($"{resolved.Name}/{resolved.MetadataToken == method.MetadataToken}/{fromHandle.Invoke(null, ["coin", "s"])}");
        Console.WriteLine($"{restoredField.Name}/{restoredField.GetValue(null)}/{restoredField.FieldHandle == field.FieldHandle}");
        Console.WriteLine(Type.GetTypeFromHandle(handle.ResolveTypeHandle(type.MetadataToken)) == type);
        Report(() => module.ResolveMethod(type.MetadataToken));
        Report(() => module.ResolveMethod(0x06ffffff));
        Report(() => handle.ResolveMethodHandle(type.MetadataToken));
        Report(() => handle.ResolveMethodHandle(0x06ffffff));
    }

    public static void BlockedFrameworkExecution()
    {
        var type = typeof(File);
        var method = type.GetMethod(nameof(File.Exists), [typeof(string)])!;
        var resolved = type.Module.ResolveMethod(method.MetadataToken)!;
        Console.WriteLine("resolved=" + resolved.Name);
        Console.WriteLine(resolved.Invoke(null, ["unavailable-mod-fixture-file"]));
    }

    private static void Report<T>(Func<T> action)
    {
        try { action(); Console.WriteLine("unexpected success"); }
        catch (Exception error) { Console.WriteLine(error.GetType().Name + "/" + (error as ArgumentException)?.ParamName); }
    }

    private static int ReadToken(Type owner, string name, int opcode, int table)
    {
        byte[] il = owner.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .GetMethodBody()!.GetILAsByteArray()!;
        for (int i = 0; i < il.Length - 4; i++)
        {
            if (il[i] == opcode && il[i + 4] == table)
            {
                return il[i + 1] | il[i + 2] << 8 | il[i + 3] << 16 | il[i + 4] << 24;
            }
        }

        throw new InvalidOperationException("Expected a metadata operand in the fixture method.");
    }

    private static int ReadForeign() => ForeignScope.Balance;
}

public static class TokenSites<T>
{
    public static Type Shape<U>() => typeof(ShapeOf<T, U>);
    public static U Choose<U>(T count, U reward) => Inventory<T>.Echo(count, reward);
    public static T? ReadBalance() => Inventory<T>.Balance;
}

public sealed class ShapeOf<T, U>;

public class Inventory<T>
{
    public static T? Balance;
    public T? Item;

    public static U Echo<U>(T count, U reward) => reward;
    public U Map<U>(T count, U reward) => reward;
}

public sealed class BonusInventory : Inventory<int>;
