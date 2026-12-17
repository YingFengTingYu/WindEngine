using Slangc.NET;
using System.Buffers.Binary;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    private sealed class GxmTarget() : NativeTarget("gxm", "gxp", "slang-gxp", "spirv")
    {
        internal override string CacheVersion => "2";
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

        internal override byte[] Compile(byte[] input, WindFxShaderStage stage, WindFxSourceDescriptor descriptor,
            ref string entryPoint) => GxpCompiler.Compile(input, stage, descriptor.Parameters);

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
            if (code.Length < 128 || !code.StartsWith("GXP\0"u8))
                throw new InvalidDataException($"Invalid GXP header in {file}");
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(code[GxpCompiler.Header.Size..]);
            if (size < 128 || size > code.Length || code.Length - size > 3)
                throw new InvalidDataException($"Invalid GXP length in {file}");
            if (((code[GxpCompiler.Header.Flags] & 1) != 0) != (stage == WindFxShaderStage.Fragment))
                throw new InvalidDataException($"Wrong GXP stage for {stage} in {file}");
        }
    }
}
