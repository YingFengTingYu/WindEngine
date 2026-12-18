using Slangc.NET;
using WindEngine.Shaders.Compiler.Direct3D9;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    private sealed class D3D9Target() : NativeTarget("d3d9", "d3d9-bytecode", "slang-d3d9-managed", "spirv")
    {
        internal override string CacheVersion => "1";

        internal override void SelectDescriptor(WindFxTargetDescriptor target)
        {
            // Only explicit selection redirects FXC. Keep stage profiles and overrides.
            if (target.Compiler.Equals("slang-d3d9", StringComparison.OrdinalIgnoreCase))
                target.Compiler = Compiler;
        }

        internal override string? ResolveProfile(string profile, WindFxShaderStage stage)
        {
            if (profile.Length == 0) return stage == WindFxShaderStage.Vertex ? "vs_3_0" : "ps_3_0";
            return D3D9ProfileMatchesStage(profile, stage) ? profile : null;
        }

        internal override void Validate(WindFxTargetDescriptor target, WindFxSourceDescriptor descriptor)
        {
            if (descriptor.Techniques.Any(t => t.Passes.Any(p => p.IsCompute)))
                throw new InvalidDataException("D3D9 does not support compute passes.");
            if (!MatchesBackend(target.Backend) || !Format.Equals(target.Format, StringComparison.OrdinalIgnoreCase)
                || target.CodeKind != WindFxShaderCodeKind.Binary || !string.IsNullOrWhiteSpace(target.Target)
                || !string.IsNullOrWhiteSpace(target.VertexSource) || !string.IsNullOrWhiteSpace(target.FragmentSource))
                throw new InvalidDataException("slang-d3d9-managed requires Backend=d3d9, Format=d3d9-bytecode, CodeKind=Binary and shared graphics Slang Source.");
            if (target.Profile.ToLowerInvariant() is not ("" or "vs_2_0" or "ps_2_0" or "vs_3_0" or "ps_3_0"))
                throw new InvalidDataException($"Unsupported managed D3D9 profile '{target.Profile}'.");
        }

        internal override IReadOnlyList<WindFxShaderParameter> Reflect(SlangReflection reflection,
            IReadOnlyList<WindFxSourceParameter> parameters) => ConvertParameters(reflection, parameters);

        internal override WindFxShader[] Compile(WindFxShader shader, WindFxSourceDescriptor descriptor, IReadOnlyList<WindFxShader> pass)
        {
            int model = shader.Profile.EndsWith("_2_0", StringComparison.Ordinal) ? 2 : 3;
            byte[] data = D3D9Compiler.Compile(shader.Data.Span, GraphicsStage(shader.Stage), ShaderParameters(descriptor), model);
            return [shader with { Data = data }];
        }

        internal override void ValidateBinary(ReadOnlySpan<byte> code, WindFxShaderStage stage, string file) =>
            D3D9Compiler.ValidateBinary(code, GraphicsStage(stage), file);
    }
}
