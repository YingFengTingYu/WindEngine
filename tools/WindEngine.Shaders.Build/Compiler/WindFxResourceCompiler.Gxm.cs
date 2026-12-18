using Slangc.NET;
using WindEngine.Shaders.Compiler.Gxm;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    private sealed class GxmTarget() : NativeTarget("gxm", "gxp", "slang-gxp", "spirv")
    {
        internal override string CacheVersion => "3";
        internal override bool HandlesCopies => true;

        internal override void Validate(WindFxTargetDescriptor target, WindFxSourceDescriptor descriptor)
        {
            bool binary = MatchesBackend(target.Backend) && Format.Equals(target.Format, StringComparison.OrdinalIgnoreCase)
                && target.CodeKind == WindFxShaderCodeKind.Binary;
            if (MatchesCompiler(target.Compiler))
            {
                if (descriptor.Techniques.Any(t => t.Passes.Any(p => p.IsCompute)))
                    throw new InvalidDataException("GXM does not support compute passes.");
                if (!binary || !string.IsNullOrWhiteSpace(target.Target) ||
                    !string.IsNullOrWhiteSpace(target.VertexSource) || !string.IsNullOrWhiteSpace(target.FragmentSource))
                    throw new InvalidDataException("slang-gxp requires Backend=gxm, Format=gxp, CodeKind=Binary and shared graphics Slang Source.");
                return;
            }
            if (!binary || !target.Compiler.Equals("copy", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(target.VertexSource) || string.IsNullOrWhiteSpace(target.FragmentSource))
                throw new InvalidDataException("GXM requires slang-gxp or copied GXP binaries for both stages.");
        }

        // GXP contains its own reflection tables, queried by the GXM driver.
        internal override IReadOnlyList<WindFxShaderParameter> Reflect(SlangReflection reflection,
            IReadOnlyList<WindFxSourceParameter> parameters) => [];

        internal override WindFxShader[] Compile(WindFxShader shader, WindFxSourceDescriptor descriptor, IReadOnlyList<WindFxShader> pass) =>
            [shader with { Data = GxpCompiler.Compile(shader.Data.Span, GraphicsStage(shader.Stage), ShaderParameters(descriptor)) }];

        // Each GXP contains a single stage and entry point. A multi-pass resource
        // can share the vertex stage and select fragment binaries by entry name.
        internal override string CopyPath(string path, string entry)
        {
            if (!path.Contains("{entry}", StringComparison.Ordinal)) return path;
            if (string.IsNullOrEmpty(entry) || entry.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')))
                throw new InvalidDataException("GXP {entry} requires a simple shader entry name.");
            return path.Replace("{entry}", entry, StringComparison.Ordinal);
        }

        internal override void ValidateBinary(ReadOnlySpan<byte> code, WindFxShaderStage stage, string file)
        {
            if (stage == WindFxShaderStage.Compute) throw new InvalidDataException("GXM does not support compute passes.");
            GxpCompiler.ValidateBinary(code, GraphicsStage(stage), file);
        }
    }
}
