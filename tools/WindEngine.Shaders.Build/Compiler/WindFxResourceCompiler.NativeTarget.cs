using Slangc.NET;
using WindEngine.Shaders.Compiler;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    // Only targets with a native compilation step participate here. Built-in
    // Slang targets keep their original descriptors and source hashes.
    private static readonly NativeTarget[] NativeTargets = [new GxmTarget(), new Deko3dTarget(), new D3D9Target(), new SdlGpuTarget()];
    internal EffectTarget? SelectedTarget { get; init; }

    internal static EffectTarget? SelectTarget(string? name)
    {
        if (name is null) return null;
        string normalized = name.ToLowerInvariant();
        if (normalized == "metal") return new MetalTarget();
        if (normalized is "d3d10" or "d3d11" or "d3d12") return new Direct3DTarget(normalized);
        return NativeTargets.FirstOrDefault(t => t.MatchesBackend(name))
            ?? throw new ArgumentException($"Unknown WindFX effect target '{name}'.", nameof(name));
    }

    private static ShaderStage GraphicsStage(WindFxShaderStage stage) => stage switch
    {
        WindFxShaderStage.Vertex => ShaderStage.Vertex,
        WindFxShaderStage.Fragment => ShaderStage.Fragment,
        _ => throw new InvalidDataException("Expected a graphics stage.")
    };

    private static ShaderParameter[] ShaderParameters(WindFxSourceDescriptor descriptor) =>
        descriptor.Parameters.Select(p => new ShaderParameter(p.Name, p.Type switch
        {
            WindFxParameterType.Float => ShaderParameterType.Float,
            WindFxParameterType.Vector2 => ShaderParameterType.Vector2,
            WindFxParameterType.Vector3 => ShaderParameterType.Vector3,
            WindFxParameterType.Vector4 => ShaderParameterType.Vector4,
            WindFxParameterType.Texture => ShaderParameterType.Texture,
            WindFxParameterType.Int => ShaderParameterType.Int,
            WindFxParameterType.Matrix4x4 => ShaderParameterType.Matrix4x4,
            _ => ShaderParameterType.Other
        })).ToArray();

    private static NativeTarget? CompilerFor(WindFxTargetDescriptor target) =>
        NativeTargets.FirstOrDefault(t => t.HandlesCompilation(target));

    internal abstract class EffectTarget(string backend)
    {
        internal string Backend { get; } = backend;
        internal virtual bool MatchesBackend(string name) => Backend.Equals(name, StringComparison.OrdinalIgnoreCase);
        internal virtual void SelectDescriptor(WindFxTargetDescriptor target) { }
        internal abstract WindFxTargetDescriptor DefaultDescriptor();
        internal abstract void ValidateVariants(WindFxShader[] variants, string path);

        internal void ValidateDocument(WindFxDocument document, string path)
        {
            foreach (var pass in document.Techniques.SelectMany(t => t.Passes))
            {
                WindFxShaderStage[] stages = pass.Shaders.Any(s => s.Stage == WindFxShaderStage.Compute)
                    ? [WindFxShaderStage.Compute] : [WindFxShaderStage.Vertex, WindFxShaderStage.Fragment];
                foreach (var stage in stages)
                {
                    var variants = pass.Shaders.Where(s => s.Stage == stage && MatchesBackend(s.Backend)).ToArray();
                    if (variants.Length == 0)
                        throw new InvalidDataException($"Missing {Backend} {stage} in {path} ({pass.Name}). Supply the Slang descriptor or rebuild the effect with a {Backend} target.");
                    ValidateVariants(variants, path);
                }
            }
        }
    }

    internal abstract class NativeTarget(string backend, string format, string compiler, string slangTarget) : EffectTarget(backend)
    {
        internal string Format { get; } = format;
        internal string Compiler { get; } = compiler;
        internal string SlangTarget { get; } = slangTarget;
        internal virtual string CompileProfile => "glsl_450";
        internal virtual string? CacheVersion => null;
        internal bool MatchesCompiler(string name) => Compiler.Equals(name, StringComparison.OrdinalIgnoreCase);

        internal virtual bool HandlesCompilation(WindFxTargetDescriptor target) => MatchesCompiler(target.Compiler);

        internal override WindFxTargetDescriptor DefaultDescriptor() => new()
        {
            Backend = Backend, Format = Format, Compiler = Compiler, CodeKind = WindFxShaderCodeKind.Binary
        };

        internal virtual string? ResolveProfile(string profile, WindFxShaderStage stage) => profile;
        internal virtual WindFxTargetDescriptor? ComputeTarget(WindFxTargetDescriptor source) => null;
        internal abstract void Validate(WindFxTargetDescriptor target, WindFxSourceDescriptor descriptor);
        internal virtual bool HandlesCopies => false;
        internal virtual string CopyPath(string path, string entry) => path;
        internal abstract void ValidateBinary(ReadOnlySpan<byte> code, WindFxShaderStage stage, string file);
        internal abstract IReadOnlyList<WindFxShaderParameter> Reflect(SlangReflection reflection,
            IReadOnlyList<WindFxSourceParameter> parameters);
        internal abstract WindFxShader[] Compile(WindFxShader shader, WindFxSourceDescriptor descriptor, IReadOnlyList<WindFxShader> pass);

        internal override void ValidateVariants(WindFxShader[] variants, string path)
        {
            foreach (var shader in variants)
            {
                if (!Format.Equals(shader.Format, StringComparison.OrdinalIgnoreCase) || shader.CodeKind != WindFxShaderCodeKind.Binary)
                    throw new InvalidDataException($"Expected a binary {Backend}/{Format} shader in {path}.");
                ValidateBinary(shader.Data.Span, shader.Stage, path);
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
