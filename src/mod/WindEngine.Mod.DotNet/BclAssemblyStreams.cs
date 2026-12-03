using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial record DotNetModProfile
    {
        internal int StreamImageCount { get; init; }
        internal int StreamImageBytes { get; init; }
    }

    public sealed partial class DotNetModBackend
    {
        /// <summary>Allows mod IL images and matching portable PDBs in its private default assembly context. Retained PE and symbol bytes share the total-byte budget.</summary>
        public DotNetModBackend WithAssemblyStreams(int maximumAssemblies = 64, int maximumTotalBytes = 16 * 1024 * 1024)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumAssemblies);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumTotalBytes);
            return new(this, profile with { StreamImageCount = maximumAssemblies, StreamImageBytes = maximumTotalBytes });
        }
    }

    internal static partial class ManagedBcl
    {
        private const string LoaderType = "System.Runtime.Loader.AssemblyLoadContext";

        internal static bool IsAssemblyStreamApi(MethodReference method) =>
            method.DeclaringType.FullName == LoaderType && !method.HasGenericParameters && (method.Name, method.HasThis) switch
            {
                ("get_Default", false) => method.Parameters.Count == 0 && method.ReturnType.FullName == LoaderType,
                ("GetLoadContext", false) => method.Parameters is [{ ParameterType.FullName: "System.Reflection.Assembly" }] &&
                    method.ReturnType.FullName == LoaderType,
                ("LoadFromStream", true) => method.ReturnType.FullName == "System.Reflection.Assembly" &&
                    method.Parameters.Count is 1 or 2 && method.Parameters.All(p => p.ParameterType.FullName == "System.IO.Stream"),
                (".ctor", true) => method.Parameters is [{ ParameterType.FullName: "System.String" }, { ParameterType.FullName: "System.Boolean" }],
                ("Unload", true) => method.Parameters.Count == 0 && method.ReturnType.MetadataType == MetadataType.Void,
                ("get_IsCollectible", true) => method.Parameters.Count == 0 && method.ReturnType.MetadataType == MetadataType.Boolean,
                _ => false
            };

        private sealed class GuestLoadContext(TypeReference type) : IFrameworkValue
        {
            public TypeReference Type { get; } = type;
        }

        private static bool TryAssemblyStream(ManagedVm vm, MethodReference site, object? target, object?[] args, out object? result)
        {
            result = null;
            if (vm.Profile.StreamImageCount == 0 || !IsAssemblyStreamApi(site))
            {
                return false;
            }
            switch (site.Name)
            {
                case "get_Default":
                    result = vm.StreamContext ??= new GuestLoadContext(site.DeclaringType); return true;
                case "GetLoadContext":
                    ArgumentNullException.ThrowIfNull(args[0], "assembly");
                    if (args[0] is not (GuestAssembly or CoreLibraryAssembly))
                    {
                        return false;
                    }

                    result = vm.StreamContext ??= new GuestLoadContext(site.DeclaringType); return true;
                case ".ctor": throw new NotSupportedException("A mod has one private default assembly load context.");
                case "Unload": throw new InvalidOperationException("The default assembly context is not collectible.");
                case "get_IsCollectible": result = false; return true;
                case "LoadFromStream" when target is GuestLoadContext:
                    ArgumentNullException.ThrowIfNull(args[0], "assembly");
                    var image = ReadImage(args[0]!);
                    var pdb = args.Length == 2 && args[1] != null ? ReadImage(args[1]!) : null;
                    var assembly = vm.Assemblies.LoadStream(image, pdb, vm.Profile.StreamImageCount, vm.Profile.StreamImageBytes, out bool added);
                    var reflected = ReflectAssembly(assembly);
                    if (added && vm.Domain.AssemblyLoadHandlers is BclDelegate handlers)
                    {
                        // Load notifications are advisory; a subscriber cannot roll back the committed image.
                        using var boundary = new IlMachine.ExceptionBoundary();
                        try { InvokeDelegate(vm, handlers, [vm.Domain, new GuestAssemblyLoadArgs(reflected)]); }
                        catch (Exception ex) when (IlMachine.Catchable(ex)) { }
                    }
                    result = reflected;
                    return true;
                default: return false;
            }

            byte[] ReadImage(object input)
            {
                long length, position;
                if (input is MemoryBuffer memory)
                {
                    length = memory.Stream.Length;
                    position = memory.Stream.Position;
                }
                else if (input is GuestObject guest)
                {
                    length = (long)StreamCall(guest, "get_Length", site.Module.TypeSystem.Int64)!;
                    position = (long)StreamCall(guest, "get_Position", site.Module.TypeSystem.Int64)!;
                }
                else
                {
                    throw new ArgumentException("Expected a guest stream.");
                }

                long remaining = checked(length - position);
                if (remaining < 0)
                {
                    throw new BadImageFormatException("The stream position is past the end of the image.");
                }

                if (remaining > vm.Profile.StreamImageBytes)
                {
                    throw new VmLimitException("Assembly stream exceeds the configured byte budget.");
                }

                for (long charged = 0; charged < remaining; charged += ManagedVm.MaxBlockBytes)
                {
                    vm.ChargeBlock((int)Math.Min(ManagedVm.MaxBlockBytes, remaining - charged));
                }
                var bytes = new byte[(int)remaining];
                if (input is MemoryBuffer buffer)
                {
                    buffer.Stream.ReadExactly(bytes);
                }
                else
                {
                    vm.TrackScalarArray(new ArrayType(site.Module.TypeSystem.Byte), bytes);
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int count = (int)StreamCall((GuestObject)input, "Read", site.Module.TypeSystem.Int32, bytes, offset, bytes.Length - offset)!;
                        if (count <= 0 || count > bytes.Length - offset)
                        {
                            throw new EndOfStreamException();
                        }

                        offset += count;
                    }
                }
                return bytes;
            }

            object? StreamCall(GuestObject stream, string name, TypeReference returns, params object?[] inputs)
            {
                var method = new MethodReference(name, returns, site.Parameters[0].ParameterType) { HasThis = true };
                if (inputs.Length != 0)
                {
                    method.Parameters.Add(new(new ArrayType(site.Module.TypeSystem.Byte)));
                    method.Parameters.Add(new(site.Module.TypeSystem.Int32));
                    method.Parameters.Add(new(site.Module.TypeSystem.Int32));
                }
                return vm.Call(method, GenericContext.Empty, stream, inputs, virtualCall: true);
            }
        }
    }

    internal sealed partial class ManagedVm
    {
        internal object? StreamContext { get; set; }
    }
}
