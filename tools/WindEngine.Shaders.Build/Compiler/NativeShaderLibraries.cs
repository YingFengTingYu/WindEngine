using System.Runtime.InteropServices;

namespace WindEngine.Build.Shaders
{
    internal static class NativeShaderLibraries
    {
        // Slang loads downstream compilers by module name. Dotnet tools have a shim directory
        // different from their managed payload directory, so resolve the package's copies first.
        // The compiler keeps native function pointers; these handles live for the build process.
        private static readonly string Directory = Path.GetDirectoryName(typeof(NativeShaderLibraries).Assembly.Location)!;
        private static readonly Lazy<nint> Glslang = new(() => NativeLibrary.Load(Path.Combine(Directory, "slang-glslang.dll")));
        private static readonly Lazy<nint[]> Dxc = new(() =>
        [
            NativeLibrary.Load(Path.Combine(Directory, "dxil.dll")),
            NativeLibrary.Load(Path.Combine(Directory, "dxcompiler.dll"))
        ]);

        private static readonly Lazy<nint[]> ShaderCross = new(() =>
        [
            NativeLibrary.Load(Path.Combine(Directory, "SDL3.dll")),
            NativeLibrary.Load(Path.Combine(Directory, "spirv-cross-c-shared.dll")),
            NativeLibrary.Load(Path.Combine(Directory, "SDL3_shadercross.dll"))
        ]);

        internal static void EnsureShaderCross()
        {
            EnsureLoaded();
            _ = ShaderCross.Value;
        }

        internal static void EnsureLoaded(bool requireDxc = true)
        {
            if (requireDxc) _ = Dxc.Value;
            _ = Glslang.Value;
        }
    }
}
