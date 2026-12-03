using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Collections.Generic;
using AssemblyDefinition = Mono.Cecil.AssemblyDefinition;
using ModuleDefinition = Mono.Cecil.ModuleDefinition;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class PackageAssemblies
    {
        private readonly HashSet<AssemblyDefinition> linkedAssemblies = [];

        private static MetadataReader ManagedMetadata(PEReader pe, string path)
        {
            if (!pe.HasMetadata || pe.PEHeaders.CorHeader is not { } cor || (cor.Flags & CorFlags.ILOnly) == 0)
                throw new BadImageFormatException($"Expected an IL-only managed image at '{path}'.");
            return pe.GetMetadataReader();
        }

        private ModuleDefinition ReadModuleImage(ReadOnlyMemory<byte> data, IAssemblyResolver resolver)
        {
            var stream = OpenImageStream(data);
            streams.Add(stream);
            return ModuleDefinition.ReadModule(stream, new ReaderParameters
            {
                AssemblyResolver = resolver,
                ReadingMode = ReadingMode.Deferred
            });
        }

        private void AddModuleImage(ModuleDefinition module, ModPackage source, ReadOnlyMemory<byte> data, string path)
        {
            images.Add(module, (data, path));
            int slash = path.LastIndexOf('/');
            int dot = path.LastIndexOf('.');
            string symbols = (dot > slash ? path[..dot] : path) + ".pdb";
            if (source.Paths.Contains(symbols)) AttachSymbols(module, source.ReadBytes(symbols));
        }

        internal static ModuleDefinition? FindModule(AssemblyDefinition assembly, string name) =>
            assembly.Modules.FirstOrDefault(module => module.Name == name);

        // Cecil 0.11.6 lazily opens File rows relative to the host file system. Its
        // reader for a standalone netmodule leaves the owning assembly unset. Bind both
        // sides before resolving types, using only images from this ModPackage.
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "modules")]
        private static extern ref Collection<ModuleDefinition> CecilModules(AssemblyDefinition assembly);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "assembly")]
        private static extern ref AssemblyDefinition CecilOwner(ModuleDefinition module);

        private void ReadLinkedModules(PEReader manifest, MetadataReader metadata, AssemblyDefinition assembly, ModPackage package,
            string path, HashSet<string> linkedPaths, IAssemblyResolver? streamResolver)
        {
            if (metadata.AssemblyFiles.Count == 0) return;
            var modules = new Collection<ModuleDefinition> { assembly.MainModule };
            CecilModules(assembly) = modules;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { assembly.MainModule.Name };
            int entryPoint = manifest.PEHeaders.CorHeader!.EntryPointTokenOrRelativeVirtualAddress;
            foreach (var handle in metadata.AssemblyFiles)
            {
                if (!metadata.GetAssemblyFile(handle).ContainsMetadata) continue;
                if (streamResolver != null)
                    throw new BadImageFormatException("Loading a linked assembly requires its modules in a mod package.");
                var file = GetManifestFile(metadata, handle, package, path);
                if (!names.Add(file.Name)) throw new BadImageFormatException($"Duplicate module '{file.Name}' in '{path}'.");
                var data = file.Read();
                using var pe = new PEReader(OpenImageStream(data));
                var child = ManagedMetadata(pe, file.Path);
                if (child.IsAssembly || child.AssemblyFiles.Count != 0 || child.GetString(child.GetModuleDefinition().Name) != file.Name)
                    throw new BadImageFormatException($"Unexpected module identity in '{file.Path}'.");

                var module = ReadModuleImage(data, this);
                CecilOwner(module) = assembly;
                modules.Add(module);
                AddModuleImage(module, package, data, file.Path);
                PrepareGlobalReferences(module, child);
                linkedAssemblies.Add(assembly);
                linkedPaths.Add(file.Path);
                if (entryPoint == MetadataTokens.GetToken(handle))
                    assembly.EntryPoint = module.EntryPoint ?? throw new BadImageFormatException($"Missing entry point in '{file.Path}'.");
            }
        }
    }
}
