using System.Runtime.InteropServices;

namespace WindEngine.Build.Shaders
{
    internal static class NativeShaderLibraries
    {
        // Slang loads downstream compilers by module name. Dotnet tools have a shim directory
        // different from their managed payload directory, so resolve the package's copies first.
        // The compiler keeps native function pointers; these handles live for the build process.
        private static readonly Lazy<nint[]> Libraries = new(() =>
        {
            string directory = Path.GetDirectoryName(typeof(NativeShaderLibraries).Assembly.Location)!;
            return new[]
            {
                "dxil.dll",
                "dxcompiler.dll",
                "slang-glslang.dll"
            }.Select(name => NativeLibrary.Load(Path.Combine(directory, name))).ToArray();
        });
        internal static void EnsureLoaded() => _ = Libraries.Value;
    }
}
