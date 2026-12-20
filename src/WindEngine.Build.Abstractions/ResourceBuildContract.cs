namespace WindEngine.Build
{
    public sealed record ResourceBuildInput(string Id, string Group, string SourceFile, IReadOnlyDictionary<string, string> Properties);
    public sealed record CompiledResource(string Id, string Group, string Type, int FormatVersion, ReadOnlyMemory<byte> Data, IReadOnlyDictionary<string, string>? Properties = null, IReadOnlyList<string>? Dependencies = null)
    {
        public CompiledAssetImage? Image { get; init; }
    }
    public sealed record CompiledAssetImage(string Encoding, string Alpha, string ColorSpace, CompiledMip[] Mips);
    public sealed record CompiledMip(int Width, int Height, long Offset, int Length, int RowPitch);
    public interface IResourceCompiler
    {
        string Type { get; }

        int FormatVersion { get; }

        string CSharpType { get; }

        CompiledResource Compile(ResourceBuildInput input);
    }

    /// <summary>Identifies pre-authored atlas pages before image encoding, independent of manifest order.</summary>
    public interface IAtlasPageProvider
    {
        IEnumerable<string> GetAtlasPages(string sourceFile);
    }

    /// <summary>Opt into persistent compilation caching. Return all input files besides SourceFile.
    /// Relative paths are resolved against the source directory. Compilers with additional
    /// untracked inputs (e.g. environment variables) should not implement this interface.</summary>
    public interface IResourceBuildInputs
    {
        IEnumerable<string> GetAdditionalInputs(ResourceBuildInput input);
    }

    public interface IResourceBuildPlugin
    {
        void Register(IResourceCompilerRegistry registry);
    }

    public interface IResourceCompilerRegistry
    {
        void Register(IResourceCompiler compiler);
    }
}
