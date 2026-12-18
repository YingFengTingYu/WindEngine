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

            // The v1.5 header uses field-relative byte offsets and instruction
            // counts in 64-bit words. Existing copy inputs may be 4-byte aligned.
            if (BinaryPrimitives.ReadUInt16LittleEndian(code[Header.Version..]) == 0x0501)
            {
                static uint Read(ReadOnlySpan<byte> data, int offset) =>
                    BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

                long primary = Header.Instructions + (long)Read(code, Header.Instructions);
                long end = primary + 8L * Read(code, Header.InstructionCount);
                if (primary < Header.Length || end <= primary || end > size)
                {
                    throw new InvalidDataException($"Invalid GXP primary instruction range in {file}");
                }

                uint count = Read(code, Header.SecondaryCount);
                if (count != 0)
                {
                    long start = Header.SecondaryStart + (long)Read(code, Header.SecondaryStart);
                    long stop = Header.SecondaryEnd + (long)Read(code, Header.SecondaryEnd);
                    if (start < Header.Length || stop != start + 8L * count || stop > size ||
                        start < end && primary < stop)
                    {
                        throw new InvalidDataException($"Invalid GXP secondary instruction range in {file}");
                    }
                }
            }
        }
    }
}
