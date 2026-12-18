using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WindEngine.Shaders.Compiler.Gxm
{
    public sealed partial class GxpCompiler
    {
        // SceGxmProgram v1.5 byte offsets. Offsets to the tables below are
        // relative to the corresponding header field, not to the program start.
        internal static class Header
        {
            internal const int Magic = 0x00;
            internal const int Version = 0x04;
            internal const int Size = 0x08;
            internal const int BinaryId = 0x0c;
            internal const int SourceId = 0x10;
            internal const int Flags = 0x14;
            internal const int BufferFlags = 0x18;
            internal const int TextureFlags = 0x1c;
            internal const int ParameterCount = 0x24;
            internal const int Parameters = 0x28;
            internal const int Varyings = 0x2c;
            internal const int RegisterCounts = 0x30;
            internal const int TempCount = 0x34;
            internal const int PhaseCounts = 0x38;
            internal const int InstructionCount = 0x3c;
            internal const int Instructions = 0x40;
            internal const int SecondaryCount = 0x44;
            internal const int SecondaryStart = 0x48;
            internal const int SecondaryEnd = 0x4c;
            internal const int DataBufferSize = 0x5c;
            internal const int DefaultUniformSize = 0x64;
            internal const int LiteralData = 0x68;
            internal const int CompilerVersion = 0x6c;
            internal const int LiteralCount = 0x70;
            internal const int Literals = 0x74;
            internal const int UniformBuffers = 0x7c;
            internal const int DependentSamplerCount = 0x80;
            internal const int DependentSamplers = 0x84;
            internal const int TextureBufferSamplers = 0x8c;
            internal const int ContainerCount = 0x90;
            internal const int Containers = 0x94;
            internal const int SamplerQueries = 0x98;
            internal const int Length = 0x9c;
        }

        private const int DefaultUniformContainer = 14;
        private const int LiteralContainer = 19;
        private enum Category { Attribute = 0, Uniform = 1, Sampler = 2 }
        private sealed record Parameter(string Name, Category Category, int Components, int Index, int Count = 1);
        private readonly List<Parameter> parameters = [];
        private readonly Dictionary<int, int> samplerBase = [];
        private readonly LiteralPool literalPool = new();
        private int[] literalLayout = [];
        private int uniformCount, literalStart;
        private Lane zero, one;

        private Lane Literal(int bits)
        {
            int i = literalPool.Intern(bits);
            return expressions.Literal(new(Sa(literalStart + (i & ~3)), i & 3), bits);
        }

        private byte[] Serialize(ReadOnlySpan<byte> spirv)
        {
            (literalLayout, var literals) = literalPool.Compact(words.SelectMany(w => w.Registers)
                .Where(r => r.Bank == Bank.Secondary && r.Index >= literalStart)
                .Select(r => (r.Index - literalStart) / 4));
            int totalSa = (literalStart + literals.Count + 3) & ~3;
            if (totalSa > 128)
            {
                throw new InvalidDataException($"GXP needs {totalSa} secondary registers (maximum 128)");
            }

            var (code, secondary) = Assemble(totalSa);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            int Position() => checked((int)stream.Position);
            void Field(int offset, int data)
            {
                int pos = Position();
                stream.Position = offset;
                writer.Write(data);
                stream.Position = pos;
            }
            void Pointer(int offset) => Field(offset, Position() - offset);
            void Align(int multiple)
            {
                while (Position() % multiple != 0)
                {
                    writer.Write((byte)0);
                }
            }

            // Preserve the single-phase sprite profiles proven by the pixel tests.
            const int vertexFlags = 0x190000, fragmentFlags = 0x181005;
            writer.Write(new byte[Header.Length]);
            Field(Header.Magic, 0x00505847); // GXP\0
            Field(Header.Version, 1 | 5 << 8 | 0x0350 << 16); // major, minor, SDK
            Field(Header.SourceId, BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(spirv)));
            Field(Header.Flags, vertex ? vertexFlags : fragmentFlags);
            if (uniformCount != 0)
            {
                Field(Header.BufferFlags, 1 << (2 * DefaultUniformContainer));
            }

            int units = 0;
            foreach (var unit in samplerBase.Keys)
            {
                units |= 2 << (4 * unit);
            }

            Field(Header.TextureFlags, units); // dependent reads, four bits per unit
            Field(Header.ParameterCount, parameters.Count);
            Field(Header.RegisterCounts, (totalSa + secondaryScratch) << 16 | (vertex ? 12 : 6));
            Field(Header.TempCount, tempCount);
            Field(Header.PhaseCounts, 1 << 16); // one primary phase, no secondary temporaries
            Field(Header.InstructionCount, code.Length);
            Field(Header.SecondaryCount, secondary.Length);
            Field(Header.DataBufferSize, totalSa - uniformCount);
            Field(Header.DefaultUniformSize, uniformCount);
            Field(Header.CompilerVersion, 0x33dc << 4);
            Field(Header.LiteralCount, literals.Count);
            Field(Header.DependentSamplerCount, samplerBase.Count);
            Field(Header.ContainerCount, (uniformCount != 0 ? 1 : 0) + (totalSa > uniformCount ? 1 : 0));
            Pointer(Header.Varyings);
            if (vertex)
            {
                // PA 0,4,8: position, UV, color. Outputs are clip position,
                // float4 COLOR0 and float2 TEXCOORD0, in that order.
                writer.Write(0xf33UL);
                writer.Write(0UL);
                writer.Write(0x0a001800);
                writer.Write(1);
                writer.Write(0UL);
            }
            else
            {
                writer.Write(0UL);
                writer.Write(0x04010000); // half4 output in PA0
                writer.Write(2);
                writer.Write(4);
                writer.Write(0x0ed0a00f); // float4 COLOR0 in PA0
                writer.Write(0);
                writer.Write(0x30);
                writer.Write(0);
                writer.Write(0x0c40000f); // float2 TEXCOORD0 in PA4
                writer.Write(0);
                writer.Write(0x10);
                writer.Write(0);
            }
            if (secondary.Length != 0)
            {
                Align(8);
            }

            Pointer(Header.SecondaryStart);
            foreach (ulong word in secondary)
            {
                writer.Write(word);
            }

            Pointer(Header.SecondaryEnd);
            Align(8);
            Pointer(Header.Instructions);
            foreach (ulong word in code)
            {
                writer.Write(word);
            }

            Pointer(Header.LiteralData);
            Pointer(Header.Literals);
            for (int i = 0; i < literals.Count; i++)
            {
                writer.Write(literalStart - uniformCount + i);
                writer.Write(literals[i]);
            }
            Pointer(Header.UniformBuffers);
            Pointer(Header.DependentSamplers);
            foreach ((int unit, int offset) in samplerBase)
            {
                writer.Write((ushort)(unit * 4));
                writer.Write((ushort)(offset - uniformCount));
            }
            Pointer(Header.TextureBufferSamplers);
            Pointer(Header.Containers);
            if (uniformCount != 0)
            {
                writer.Write(DefaultUniformContainer);
                writer.Write(uniformCount << 16);
            }
            if (totalSa > uniformCount)
            {
                writer.Write(LiteralContainer);
                writer.Write((totalSa - uniformCount) << 16 | uniformCount);
            }
            Pointer(Header.Parameters);
            int table = Position();
            foreach (var p in parameters)
            {
                writer.Write(0);
                writer.Write((int)p.Category | p.Components << 8 | (p.Category == Category.Uniform ? DefaultUniformContainer << 12 : 0));
                writer.Write(p.Count);
                writer.Write(p.Index);
            }
            if (samplerBase.Count != 0)
            {
                Pointer(Header.SamplerQueries);
                for (int i = 0; i < 16; i++)
                {
                    writer.Write((ushort)(samplerBase.ContainsKey(i) ? 0x302 : 0));
                }
            }
            foreach (var p in parameters)
            {
                Pointer(table);
                table += 16;
                writer.Write(Encoding.UTF8.GetBytes(p.Name));
                writer.Write((byte)0);
            }
            Field(Header.Size, Position());
            Align(4);
            Field(Header.BinaryId, BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(stream.ToArray())));
            return stream.ToArray();
        }
    }
}
