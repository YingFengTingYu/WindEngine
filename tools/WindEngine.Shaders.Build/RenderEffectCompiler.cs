using WindEngine.Build.Shaders;

namespace WindEngine.Build
{
    public sealed class RenderEffectCompiler : IResourceCompiler
    {
        private WindFxResourceCompiler.EffectTarget? selectedTarget;

        public string? Target
        {
            get => selectedTarget?.Backend;
            set => selectedTarget = WindFxResourceCompiler.SelectTarget(value);
        }

        public string Type => "wind.effect";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.Graphics.Rendering.RenderEffectDefinition";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            byte[] bytes = CompileFileCore(input.SourceFile, selectedTarget);
            return new CompiledResource(input.Id, input.Group, Type, FormatVersion, bytes, input.Properties);
        }

        public static byte[] CompileFile(string path) => CompileFileCore(path, null);

        public static byte[] CompileFile(string path, string target) =>
            CompileFileCore(path, WindFxResourceCompiler.SelectTarget(target));

        internal string CacheFingerprint(string path, Action<string> record)
        {
            path = ResolveInput(path, selectedTarget);
            record(path);
            if (!path.EndsWith(".windfx.json", StringComparison.OrdinalIgnoreCase)) return Target ?? "";
            var compiler = new WindFxResourceCompiler { SelectedTarget = selectedTarget, InputRead = record };
            return compiler.CalculateSourceHash(path);
        }

        private static string ResolveInput(string path, WindFxResourceCompiler.EffectTarget? target)
        {
            path = Path.GetFullPath(path);
            if (target != null && (OperatingSystem.IsWindows() || target.Backend == "metal") && path.EndsWith(".windfx", StringComparison.OrdinalIgnoreCase)
                && File.Exists(path + ".json"))
                path += ".json";
            return path;
        }

        private static byte[] CompileFileCore(string path, WindFxResourceCompiler.EffectTarget? target)
        {
            path = ResolveInput(path, target);
            if (path.EndsWith(".windfx.json", StringComparison.OrdinalIgnoreCase))
            {
                WindFxResourceCompiler compiler = new() { SelectedTarget = target };
                return compiler.Compile(path, compiler.CalculateSourceHash(path));
            }

            byte[] bytes = File.ReadAllBytes(path);
            if (!WindFxDocument.TryRead(bytes, out var document, out string? error))
            {
                throw new InvalidDataException(error);
            }

            target?.ValidateDocument(document, path);

            return bytes;
        }

        public static byte[] CreateDeko3dHeader(byte[] bytes) => WindFxResourceCompiler.CreateDeko3dHeader(bytes);
    }
}
