using System.Reflection;
using System.Runtime.CompilerServices;
using WindEngine.Mod;

namespace Fixture
{
    public static class Assets
    {
        [ModCallback("assets")]
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Read(int operation)
        {
            var assembly = Assembly.GetExecutingAssembly();
            if (operation == 0)
            {
                var metadata = assembly.GetManifestResourceInfo("Fixture.Icons")!;
                using var first = assembly.GetManifestResourceStream(typeof(Assets), "Icons")!;
                using var second = assembly.GetManifestResourceStream("Fixture.Icons")!;
                if (first.CanWrite || metadata.FileName != null || metadata.ReferencedAssembly != null ||
                    metadata.ResourceLocation != (ResourceLocation.Embedded | ResourceLocation.ContainedInManifestFile) ||
                    assembly.GetManifestResourceStream("missing") != null)
                {
                    return -1;
                }

                first.ReadByte();
                return first.ReadByte() + second.ReadByte();
            }
            if (operation == 1)
            {
                var metadata = assembly.GetManifestResourceInfo("LevelData")!;
                if (metadata.FileName != "linked.txt" || metadata.ResourceLocation != 0)
                {
                    return -1;
                }

                using var stream = assembly.GetManifestResourceStream("LevelData")!;
                return stream.ReadByte();
            }
            if (operation == 2)
            {
                return assembly.GetManifestResourceNames().Length;
            }

            if (operation == 3)
            {
                var facade = Assembly.Load("AssetFacade");
                var info = facade.GetManifestResourceInfo("Fixture.Icons")!;
                if (info.ReferencedAssembly != assembly || info.FileName != null ||
                    info.ResourceLocation != (ResourceLocation.Embedded | ResourceLocation.ContainedInAnotherAssembly | ResourceLocation.ContainedInManifestFile))
                {
                    return -1;
                }

                using var stream = facade.GetManifestResourceStream("Fixture.Icons")!;
                return stream.ReadByte();
            }
            if (operation == 4 || operation == 5)
            {
                var name = operation == 4 ? "AssetRules, Version=99.0.0.0, Culture=neutral, PublicKeyToken=null" :
                    "AssetRules, Version=99.0.0.0, Culture=neutral, PublicKeyToken=0000000000000001";
                return Assembly.Load(name) == assembly ? 1 : 0;
            }
            if (operation == 6)
            {
                var module = assembly.ManifestModule;
                var modules = assembly.GetLoadedModules(false);
                var loaded = assembly.GetLoadedModules();
                if (modules.Length != 1 || loaded.Length != 1 || module.IsResource() ||
                    !ReferenceEquals(module, modules[0]) || !ReferenceEquals(module, loaded[0]) ||
                    !ReferenceEquals(typeof(Assets).Module, module) || !ReferenceEquals(module.Assembly, assembly) ||
                    !ReferenceEquals(assembly.GetModule(module.ScopeName.ToUpperInvariant()), module) ||
                    assembly.GetModule("missing.netmodule") != null)
                {
                    return -1;
                }
                modules[0] = null!;
                int count = 0;
                foreach (var item in assembly.Modules)
                {
                    if (!ReferenceEquals(item, module))
                    {
                        return -1;
                    }
                    count++;
                }
                try { assembly.GetModule(null!); return -1; }
                catch (ArgumentNullException) { }
                try { assembly.GetModule(""); return -1; }
                catch (ArgumentException) { }
                try { assembly.GetModules(false); return -1; }
                catch (FileLoadException) { }
                return count + loaded.Length + modules.Length;
            }
            if (operation == 7)
            {
                var facade = Assembly.Load("AssetFacade");
                return facade.GetModules().Length + facade.GetModules(true).Length;
            }
            return -1;
        }
    }
}
