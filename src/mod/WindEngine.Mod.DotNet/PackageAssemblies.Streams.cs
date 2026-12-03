using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class PackageAssemblies
    {
        private readonly HashSet<ModuleDefinition> streamModules = [];
        private int streamBytes;

        internal bool IsStreamModule(ModuleDefinition module) => streamModules.Contains(module);

        internal AssemblyDefinition LoadStream(byte[] image, byte[]? pdb, int maximumCount, int maximumBytes, out bool added)
        {
            // Stage all metadata first. A malformed image must not reserve a name or install
            // part of a type table in a session which catches the load exception and retries.
            added = false;
            using var staging = new PackageAssemblies();
            const string path = "stream.dll";
            AssemblyDefinition assembly;
            try
            {
                assembly = staging.AddPackage(new ModPackage(path, new Dictionary<string, byte[]> { [path] = image }), false, this)!;
            }
            catch (Exception ex) when (ex is EndOfStreamException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
            {
                throw new BadImageFormatException("Invalid streamed managed image.", ex);
            }
            catch (InvalidDataException ex)
            {
                throw new FileLoadException(ex.Message, ex);
            }
            if (assemblies.TryGetValue(assembly.Name.Name, out var old))
            {
                if (SameAssembly(assembly.Name, old.Name) && assembly.MainModule.Mvid == old.MainModule.Mvid)
                {
                    return old;
                }
                throw new FileLoadException($"A different image for '{assembly.Name.Name}' already exists in this mod.");
            }
            if (streamModules.Count >= maximumCount || image.Length > maximumBytes - streamBytes)
            {
                throw new VmLimitException("The mod exceeded its streamed assembly budget.");
            }
            bool keepSymbols = pdb is { Length: > 0 } && staging.AttachSymbols(assembly.MainModule, pdb);
            if (keepSymbols && pdb!.Length > maximumBytes - streamBytes - image.Length)
            {
                throw new VmLimitException("The mod exceeded its streamed assembly and symbol budget.");
            }

            assemblies.Add(assembly.Name.Name, assembly);
            foreach (var item in staging.types)
            {
                types.Add(item.Key, item.Value);
            }

            foreach (var item in staging.forwarders)
            {
                forwarders.Add(item.Key, item.Value);
            }

            foreach (var item in staging.resources)
            {
                resources.Add(item.Key, item.Value);
            }

            var stored = staging.images[assembly.MainModule];
            images.Add(assembly.MainModule, (stored.Data, "stream/" + assembly.MainModule.Mvid.ToString("N") + ".dll"));
            streams.AddRange(staging.streams);
            if (keepSymbols)
            {
                symbols.Add(assembly.MainModule, staging.symbols[assembly.MainModule]);
                staging.symbols.Clear();
                streamBytes += pdb!.Length;
            }
            staging.assemblies.Clear();
            staging.streams.Clear();
            streamModules.Add(assembly.MainModule);
            streamBytes += image.Length;
            added = true;
            return assembly;
        }
    }
}
