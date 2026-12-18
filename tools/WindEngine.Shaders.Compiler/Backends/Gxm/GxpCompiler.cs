using System.Buffers.Binary;
using WindEngine.Shaders.Compiler.Spirv;

namespace WindEngine.Shaders.Compiler.Gxm
{

    /// <summary>Generates a single GXM sprite program from an inlined Slang SPIR-V module.</summary>
    public sealed partial class GxpCompiler
    {
        private GxpCompiler() { }

        public static byte[] Compile(ReadOnlySpan<byte> spirv, ShaderStage stage, IReadOnlyList<ShaderParameter> parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            ShaderModule module = SpirvReader.Read(spirv, stage);
            var compiler = new GxpCompiler { vertex = stage == ShaderStage.Vertex };
            compiler.Bind(module, parameters);
            compiler.Lower();
            return compiler.Serialize(spirv);
        }

        public static void ValidateBinary(ReadOnlySpan<byte> code, ShaderStage stage, string file = "GXP")
        {
            if (stage is not (ShaderStage.Vertex or ShaderStage.Fragment))
            {
                throw new ArgumentOutOfRangeException(nameof(stage));
            }

            if (code.Length < 128 || !code.StartsWith("GXP\0"u8))
            {
                throw new InvalidDataException($"Invalid GXP header in {file}");
            }

            uint size = BinaryPrimitives.ReadUInt32LittleEndian(code[Header.Size..]);
            if (size < 128 || size > code.Length || code.Length - size > 3)
            {
                throw new InvalidDataException($"Invalid GXP length in {file}");
            }

            if (((code[Header.Flags] & 1) != 0) != (stage == ShaderStage.Fragment))
            {
                throw new InvalidDataException($"Wrong GXP stage for {stage} in {file}");
            }
        }
    }
}
