using WindEngine.Build.Shaders;

namespace WindEngine.Build
{
    public sealed class RenderEffectCompiler : IResourceCompiler
    {
        public string Type => "wind.effect";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.Graphics.Rendering.RenderEffectDefinition";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            byte[] bytes = CompileFile(input.SourceFile);
            return new CompiledResource(input.Id, input.Group, Type, FormatVersion, bytes, input.Properties);
        }

        public static byte[] CompileFile(string path)
        {
            path = Path.GetFullPath(path);
            if (path.EndsWith(".windfx.json", StringComparison.OrdinalIgnoreCase))
            {
                WindFxResourceCompiler compiler = new();
                return compiler.Compile(path, compiler.CalculateSourceHash(path));
            }

            byte[] bytes = File.ReadAllBytes(path);
            if (!WindFxDocument.TryRead(bytes, out _, out string? error))
            {
                throw new InvalidDataException(error);
            }

            return bytes;
        }

        public static byte[] CreateDeko3dHeader(byte[] bytes) => WindFxResourceCompiler.CreateDeko3dHeader(bytes);
    }
}
