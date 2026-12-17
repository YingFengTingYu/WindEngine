using Slangc.NET;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    // Only targets with a native compilation step participate here. Built-in
    // Slang targets keep their original descriptors and source hashes.
    private static readonly NativeTarget[] NativeTargets = [new GxmTarget(), new Deko3dTarget()];
    internal NativeTarget? SelectedTarget { get; init; }

    internal static NativeTarget? SelectTarget(string? name)
    {
        if (name is null) return null;
        return NativeTargets.FirstOrDefault(t => t.MatchesBackend(name))
            ?? throw new ArgumentException($"Unknown WindFX effect target '{name}'.", nameof(name));
    }

    private static NativeTarget? CompilerFor(WindFxTargetDescriptor target) =>
        NativeTargets.FirstOrDefault(t => t.MatchesCompiler(target.Compiler));

    internal abstract class NativeTarget(string backend, string format, string compiler, string slangTarget)
    {
        internal string Backend { get; } = backend;
        internal string Format { get; } = format;
        internal string Compiler { get; } = compiler;
        internal string SlangTarget { get; } = slangTarget;
        internal virtual string CompileProfile => "glsl_450";
        internal virtual string? CacheVersion => null;
        internal bool MatchesBackend(string name) => Backend.Equals(name, StringComparison.OrdinalIgnoreCase);
        internal bool MatchesCompiler(string name) => Compiler.Equals(name, StringComparison.OrdinalIgnoreCase);

        internal virtual WindFxTargetDescriptor DefaultDescriptor() => new()
        {
            Backend = Backend, Format = Format, Compiler = Compiler, CodeKind = WindFxShaderCodeKind.Binary
        };

        internal virtual WindFxTargetDescriptor? ComputeTarget(WindFxTargetDescriptor source) => null;
        internal abstract void Validate(WindFxTargetDescriptor target, WindFxSourceDescriptor descriptor);
        internal virtual bool HandlesCopies => false;
        internal virtual string CopyPath(string path, string entry) => path;
        internal abstract void ValidateBinary(ReadOnlySpan<byte> code, WindFxShaderStage stage, string file);
        internal abstract IReadOnlyList<WindFxShaderParameter> Reflect(SlangReflection reflection,
            IReadOnlyList<WindFxSourceParameter> parameters);
        internal abstract byte[] Compile(byte[] input, WindFxShaderStage stage, WindFxSourceDescriptor descriptor,
            ref string entryPoint);

        internal void ValidateDocument(WindFxDocument document, string path)
        {
            foreach (var pass in document.Techniques.SelectMany(t => t.Passes))
            {
                WindFxShaderStage[] stages = pass.Shaders.Any(s => s.Stage == WindFxShaderStage.Compute)
                    ? [WindFxShaderStage.Compute] : [WindFxShaderStage.Vertex, WindFxShaderStage.Fragment];
                foreach (var stage in stages)
                {
                    var variants = pass.Shaders.Where(s => s.Stage == stage && MatchesBackend(s.Backend)
                        && Format.Equals(s.Format, StringComparison.OrdinalIgnoreCase) && s.CodeKind == WindFxShaderCodeKind.Binary);
                    bool found = false;
                    foreach (var shader in variants)
                    {
                        ValidateBinary(shader.Data.Span, stage, path);
                        found = true;
                    }
                    if (!found)
                        throw new InvalidDataException($"Missing {Backend} {stage} in {path} ({pass.Name}). Supply the Slang descriptor or rebuild the effect with a {Backend} target.");
                }
            }
        }
    }

    private static NativeTarget? CopyTarget(WindFxTargetDescriptor target) =>
        NativeTargets.FirstOrDefault(t => t.HandlesCopies && t.MatchesBackend(target.Backend));

    private static string EntryPoint(WindFxTargetDescriptor target, WindFxPassDescriptor pass, WindFxShaderStage stage) =>
        stage switch
        {
            WindFxShaderStage.Compute => pass.ComputeEntry,
            WindFxShaderStage.Vertex => string.IsNullOrWhiteSpace(target.VertexEntry) ? pass.VertexEntry : target.VertexEntry,
            _ => string.IsNullOrWhiteSpace(target.FragmentEntry) ? pass.FragmentEntry : target.FragmentEntry
        };

    private static IEnumerable<string> CopySources(WindFxTargetDescriptor target, WindFxSourceDescriptor descriptor)
    {
        var native = CopyTarget(target);
        if (native is null)
        {
            yield return target.VertexSource;
            yield return target.FragmentSource;
            yield break;
        }
        foreach (var pass in descriptor.Techniques.SelectMany(t => t.Passes).Where(p => !p.IsCompute))
        {
            yield return native.CopyPath(target.VertexSource, EntryPoint(target, pass, WindFxShaderStage.Vertex));
            yield return native.CopyPath(target.FragmentSource, EntryPoint(target, pass, WindFxShaderStage.Fragment));
        }
    }
}
