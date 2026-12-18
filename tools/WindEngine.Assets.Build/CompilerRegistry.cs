namespace WindEngine.Build
{
    public sealed class CompilerRegistry : IResourceCompilerRegistry
    {
        private readonly Dictionary<(string, int), IResourceCompiler> compilers = new();
        public void Register(IResourceCompiler compiler) => this.compilers.Add((compiler.Type, compiler.FormatVersion), compiler);
        public IResourceCompiler Get(string type, int version) => this.compilers.TryGetValue((type, version), out IResourceCompiler compiler) ? compiler : throw new InvalidDataException($"No compiler registered for {type} v{version}.");
    }

    internal sealed class PassthroughCompiler(string type, string csharpType) : IResourceCompiler
    {
        public string Type => type;
        public int FormatVersion => 1;
        public string CSharpType => csharpType;

        public CompiledResource Compile(ResourceBuildInput input)
        {
            if (Path.GetExtension(input.SourceFile).Equals(".basis", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("Basis textures are not supported.");
            }

            Dictionary<string, string> properties = new(input.Properties, StringComparer.Ordinal);
            properties.TryAdd("extension", Path.GetExtension(input.SourceFile).ToLowerInvariant());
            return new CompiledResource(input.Id, input.Group, Type, FormatVersion, File.ReadAllBytes(input.SourceFile), properties);
        }
    }

    internal static class BuildFiles
    {
        internal static void WriteAtomically(string path, byte[] data)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, data);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }
    }
}
