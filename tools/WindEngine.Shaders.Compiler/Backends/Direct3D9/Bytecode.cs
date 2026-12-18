using System.Runtime.InteropServices;

namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        // D3DSHADER_PARAM_REGISTER_TYPE and D3DSHADER_INSTRUCTION_OPCODE_TYPE.
        private enum Bank { Temp = 0, Input = 1, Const = 2, Texture = 3, Position = 4, Attribute = 5, Output = 6, ConstInt = 7, ColorOut = 8, Sampler = 10 }
        private enum Opcode
        {
            Mov = 1, Add = 2, Mad = 4, Mul = 5, Rcp = 6, Rsq = 7, Dp3 = 8, Dp4 = 9, Min = 10, Max = 11,
            Slt = 12, Sge = 13, Exp = 14, Log = 15, Frc = 19, Loop = 27, EndLoop = 29, Dcl = 31, Abs = 35,
            Rep = 38, EndRep = 39, If = 40, IfC = 41, Else = 42, EndIf = 43, Break = 44, BreakC = 45,
            DefB = 47, DefI = 48, TexLd = 66, Def = 81, Cmp = 88, TexLdL = 95,
            Comment = 0xfffe, End = 0xffff
        }

        private readonly record struct Reg(Bank Bank, int Index);
        private readonly record struct Lane(Reg Reg, int Component);
        private readonly record struct Source(Reg Reg, int Swizzle = 0xe4, bool Negate = false);
        private sealed record Operation(Opcode Opcode, Reg? Destination, int Mask, Source[] Sources, int Control = 0);

        private readonly List<uint> declarations = [];
        private readonly List<Operation> operations = [];
        private int nextTemp;

        private Reg Temp() => new(Bank.Temp, nextTemp++);
        private static int Mask(int width) => (1 << width) - 1;

        // The register file number straddles bits 28..30 and 11..12.
        private static uint Register(Reg reg) => 0x80000000u | ((uint)reg.Bank & 7) << 28 |
            ((uint)reg.Bank & 24) << 8 | (uint)reg.Index;

        private void Declare(uint usage, Reg reg, int width)
        {
            declarations.Add(2u << 24 | (uint)Opcode.Dcl);
            declarations.Add(0x80000000u | usage);
            declarations.Add(Register(reg) | (uint)Mask(width) << 16);
        }

        private void Emit(Opcode op, Reg dst, int mask, params Source[] sources) =>
            operations.Add(new Operation(op, dst, mask, sources));

        private void Flow(Opcode op, int control = 0, params Source[] sources) =>
            operations.Add(new Operation(op, null, 0, sources, control));

        private byte[] Encode()
        {
            int constants = uniformCount + (literals.Count + 3) / 4;
            if (constants > (vertex ? 256 : major == 3 ? 224 : 32))
            {
                throw new InvalidDataException("D3D9 float constant register limit exceeded.");
            }

            int samples = operations.Count(op => op.Opcode is Opcode.TexLd or Opcode.TexLdL);
            int slots = operations.Sum(op => op.Opcode switch
            {
                Opcode.Rep or Opcode.IfC or Opcode.BreakC => 3,
                Opcode.EndRep or Opcode.TexLdL => 2,
                _ => 1
            });
            if (major == 2 && !vertex ? samples > 32 || slots - samples > 64 : slots > (major == 3 ? 512 : 256))
            {
                throw new InvalidDataException("D3D9 shader instruction budget exceeded.");
            }

            List<uint> code = [(vertex ? 0xfffe0000u : 0xffff0000u) | (uint)major << 8];
            uint[] bits = new uint[(constants - uniformCount) * 4];
            foreach (var (literal, lane) in literals)
            {
                bits[(lane.Reg.Index - uniformCount) * 4 + lane.Component] = unchecked((uint)literal);
            }

            for (int i = 0; i < bits.Length; i += 4)
            {
                code.Add(5u << 24 | (uint)Opcode.Def);
                code.Add(Register(new Reg(Bank.Const, uniformCount + i / 4)) | 0xf0000);
                code.AddRange(bits.AsSpan(i, 4));
            }
            if (operations.Any(op => op.Opcode == Opcode.Rep))
            {
                // D3D9 REP takes a static i# limit. Each dynamic exit emits BREAK.
                code.Add(5u << 24 | (uint)Opcode.DefI);
                code.Add(Register(new Reg(Bank.ConstInt, 0)) | 0xf0000);
                code.AddRange([255u, 0u, 0u, 0u]);
            }
            code.AddRange(declarations);

            var intervals = new LiveIntervals(nextTemp);
            for (int i = 0; i < operations.Count; i++)
            {
                var op = operations[i];
                if (op.Destination is { Bank: Bank.Temp } dst)
                {
                    intervals.Touch(dst.Index, i);
                }

                foreach (var source in op.Sources)
                {
                    if (source.Reg.Bank == Bank.Temp)
                    {
                        intervals.Touch(source.Reg.Index, i);
                    }
                }
            }
            Stack<int> headers = new();
            for (int i = 0; i < operations.Count; i++)
            {
                if (operations[i].Opcode == Opcode.Rep)
                {
                    headers.Push(i);
                }

                if (operations[i].Opcode == Opcode.EndRep)
                {
                    intervals.ExtendLoop(headers.Pop(), i);
                }
            }
            int[] allocation = intervals.Allocate("D3D9", major == 2 ? 12 : 32, out _);
            Reg Physical(Reg reg) => reg.Bank == Bank.Temp ? new Reg(Bank.Temp, allocation[reg.Index]) : reg;
            foreach (var op in operations)
            {
                int length = (op.Destination.HasValue ? 1 : 0) + op.Sources.Length;
                code.Add((uint)length << 24 | (uint)op.Control << 16 | (uint)op.Opcode);
                if (op.Destination is Reg destination)
                {
                    code.Add(Register(Physical(destination)) | (uint)op.Mask << 16);
                }

                foreach (var (reg, swizzle, negate) in op.Sources)
                {
                    code.Add(Register(Physical(reg)) | (uint)swizzle << 16 | (negate ? 1u << 24 : 0u));
                }
            }
            code.Add((uint)Opcode.End);
            return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(code)).ToArray();
        }
    }
}
