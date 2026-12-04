using System;
using System.Runtime.CompilerServices;
using WindEngine.Mod;

namespace LinkedScores;

public static class ManifestScore
{
    public static int Value;

    public static int Read(int points) => Value + points;

    [ModuleInitializer]
    internal static void Initialize() => Value += 10;

    [ModCallback("linked.award")]
    public static string Award(int points)
    {
        Value += points;
        ExtraScore.Value += points * 2;
        SharedCounter<int>.Value += points;
        SharedCounter<string>.Value++;
        return string.Concat(new[] { Value.ToString(), "/", ExtraScore.Adjust(points).ToString(), "/",
            SharedCounter<int>.Value.ToString(), "/", SharedCounter<string>.Value.ToString(), "/",
            SharedCounter<int>.Echo("coins") });
    }

    [ModCallback("linked.content")]
    public static int ReadContent()
    {
        using var stream = typeof(ExtraScore).Assembly.GetManifestResourceStream("LinkedScores.Awards")!;
        return stream.ReadByte();
    }

    [ModCallback("linked.reflect")]
    public static int Reflect()
    {
        var local = typeof(ManifestScore);
        var linked = typeof(ExtraScore);
        var assembly = local.Assembly;
        var main = local.Module;
        var child = linked.Module;
        Check(ReferenceEquals(assembly, linked.Assembly) && ReferenceEquals(child.Assembly, assembly), "Assembly identity");
        Check(ReferenceEquals(main, assembly.ManifestModule) && ReferenceEquals(child, assembly.GetModule(child.Name)), "Module identity");
        Check(main.ModuleVersionId != child.ModuleVersionId && !main.ModuleHandle.Equals(child.ModuleHandle), "Distinct module identities");
        var loaded = assembly.GetLoadedModules(false);
        Check(loaded.Length == 2 && ReferenceEquals(loaded[0], main) && ReferenceEquals(loaded[1], child), "Loaded code modules");
        Check(assembly.GetLoadedModules(true).Length == 2, "Resource module starts unloaded");
        int codeModules = 0;
        foreach (var module in assembly.Modules)
        {
            Check(ReferenceEquals(module, main) || ReferenceEquals(module, child), "Code-module enumeration");
            codeModules++;
        }
        Check(codeModules == 2, "Code-module count");
        var code = assembly.GetModules(false);
        Check(code.Length == 2 && ReferenceEquals(code[0], main) && ReferenceEquals(code[1], child), "GetModules(false) omits resources");
        Check(assembly.GetLoadedModules(true).Length == 2, "GetModules(false) keeps resource module unloaded");
        var all = assembly.GetModules(true);
        Check(all.Length == 3 && ReferenceEquals(all[0], main) && ReferenceEquals(all[1], child), "GetModules(true) includes resources");
        var raw = all[2];
        Check(ReferenceEquals(raw, assembly.GetModule("AWARDS.TXT")) && ReferenceEquals(raw.Assembly, assembly), "Resource module identity");
        Check(raw.IsResource() && raw.Name == "awards.txt" && raw.ScopeName == "awards.txt", "Resource module metadata");
        Equal(0, raw.MetadataToken, "Resource module metadata token");
        Check(raw.ModuleHandle.Equals(assembly.GetModule("awards.txt")!.ModuleHandle) &&
            !raw.ModuleHandle.Equals(ModuleHandle.EmptyHandle) && !raw.ModuleHandle.Equals(child.ModuleHandle), "Resource module handle identity");
        try
        {
            raw.ModuleHandle.ResolveTypeHandle(linked.MetadataToken);
            throw new InvalidOperationException("A resource module cannot resolve a code type token.");
        }
        catch (NotSupportedException)
        {
        }
        Check(raw.GetTypes().Length == 0 && raw.GetType("LinkedScores.ExtraScore", throwOnError: true, ignoreCase: false) == null, "Resource module has no types");
        Check(assembly.GetLoadedModules(false).Length == 2, "GetLoadedModules(false) omits loaded resources");
        Check(ReferenceEquals(raw, assembly.GetLoadedModules(true)[2]), "GetLoadedModules(true) includes loaded resources");
        bool enumeratedRaw = false;
        foreach (var module in assembly.Modules)
        {
            enumeratedRaw |= ReferenceEquals(module, raw);
        }
        Check(enumeratedRaw, "Modules includes the loaded resource");
        Check(assembly.GetType("LinkedScores.ExtraScore") == linked && main.GetType("LinkedScores.ExtraScore") == null, "Assembly and module type lookup");
        Check(child.GetType("LinkedScores.ManifestScore") == null && child.GetType("LinkedScores.ExtraScore") == linked, "Linked module type lookup");

        var nested = typeof(ExtraScore.Tier);
        var secret = child.GetType("LinkedScores.SecretScores")!;
        Check(Contains(assembly.GetTypes(), local) && Contains(assembly.GetTypes(), secret), "Assembly types");
        Check(Contains(assembly.GetExportedTypes(), nested) && !Contains(assembly.GetExportedTypes(), secret), "Assembly exported types");
        Check(Contains(child.GetTypes(), secret) && !Contains(child.GetTypes(), local), "Module types");

        int typeToken = local.MetadataToken;
        int methodToken = local.GetMethod(nameof(Read))!.MetadataToken;
        int fieldToken = local.GetField(nameof(Value))!.MetadataToken;
        Check(typeToken == linked.MetadataToken && methodToken == linked.GetMethod(nameof(ExtraScore.Adjust))!.MetadataToken &&
            fieldToken == linked.GetField(nameof(ExtraScore.Value))!.MetadataToken, "Fixture must reuse metadata tokens");
        Check(main.ResolveType(typeToken) == local && child.ResolveType(typeToken) == linked, "Module-local type tokens");
        var localMethod = main.ResolveMethod(methodToken)!;
        var linkedMethod = child.ResolveMethod(methodToken)!;
        Check(ReferenceEquals(localMethod.Module, main) && ReferenceEquals(linkedMethod.Module, child), "Module-local method tokens");
        Equal(15, (int)localMethod.Invoke(null, [5])!, "Invoke manifest method resolved by token");
        Equal(31, (int)linkedMethod.Invoke(null, [5])!, "Invoke linked method resolved by token");
        Equal(10, (int)main.ResolveField(fieldToken)!.GetValue(null)!, "Read manifest field resolved by token");
        Equal(21, (int)child.ResolveField(fieldToken)!.GetValue(null)!, "Read linked field resolved by token");

        RuntimeHelpers.RunModuleConstructor(main.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(child.ModuleHandle);
        Check(Value == 10 && ExtraScore.Value == 21, "Each module initializer runs once");
        return 1;
    }

    private static bool Contains(Type[] types, Type expected)
    {
        foreach (var type in types)
        {
            if (type == expected)
            {
                return true;
            }
        }
        return false;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void Equal(int expected, int actual, string message)
    {
        if (expected != actual)
        {
            throw new InvalidOperationException(message + ": expected " + expected.ToString() + ", got " + actual.ToString());
        }
    }
}
