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
        private readonly record struct Lane(Reg Reg, int Component, bool Negate = false, bool Absolute = false)
        {
            internal bool SameSource(Lane other) => Reg == other.Reg && Negate == other.Negate && Absolute == other.Absolute;
        }
        private readonly record struct Source(Reg Reg, int Swizzle = 0xe4, bool Negate = false, bool Absolute = false);
        private sealed record Operation(Opcode Opcode, Reg? Destination, int Mask, Source[] Sources, int Control = 0,
            bool Saturate = false);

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

        private LiveIntervals RegisterIntervals()
        {
            var intervals = new LiveIntervals(nextTemp);
            for (int i = 0; i < operations.Count; i++)
            {
                var op = operations[i];
                if (op.Destination is { Bank: Bank.Temp } dst)
                {
                    intervals.Touch(dst.Index, i, afterReads:
                        op.Opcode is not (Opcode.Cmp or Opcode.TexLd or Opcode.TexLdL));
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
            return intervals;
        }

        private bool AllocateTemps(int limit, out int[] registers, out int[] components, out int failed)
        {
            var intervals = RegisterIntervals();
            components = [];
            bool fits = intervals.TryAllocate(limit, out registers, out int vectors, out failed);
            if (fits && vectors <= 1)
            {
                return true;
            }

            // A virtual scalar must be written only to X and read only as XXXX.
            // CMP and texture destinations retain all four lanes to avoid aliases.
            bool[] scalar = Enumerable.Repeat(true, nextTemp).ToArray();
            foreach (var op in operations)
            {
                if (op.Destination is { Bank: Bank.Temp } dst &&
                    (op.Mask != 1 || op.Opcode is Opcode.Cmp or Opcode.TexLd or Opcode.TexLdL))
                {
                    scalar[dst.Index] = false;
                }

                foreach (var src in op.Sources)
                {
                    if (src.Reg.Bank == Bank.Temp && src.Swizzle != 0)
                    {
                        scalar[src.Reg.Index] = false;
                    }
                }
            }
            if (!intervals.TryAllocate(limit, scalar, out var packed, out var offsets, out int count, out _) ||
                fits && count >= vectors)
            {
                return fits;
            }

            registers = packed;
            components = offsets;
            return true;
        }

        private bool TryAllocateRegisters(int limit, out int[] registers, out int[] components, out string? error)
        {
            if (!AllocateTemps(limit, out registers, out components, out int failed))
            {
                error = $"D3D9 register pressure exceeds {limit} vectors at instruction {failed}";
                return false;
            }

            error = null;
            // Only ps_2_0 has this limit. Fewer than four reads cannot exceed it.
            if (!vertex && major == 2 && operations.Count(op => op.Opcode == Opcode.TexLd) > MaxTextureOrder &&
                !TextureOrdersFit(registers, limit))
            {
                components = [];
                return TryAllocateTextureTemps(limit, out registers, out error);
            }
            return true;
        }

        private byte[] Encode(bool allowMad)
        {
            // Fusing a multiply into a later add keeps both inputs live longer.
            // If the optimized schedule does not fit, allocate the original one.
            int limit = major == 2 ? 12 : 32;
            var original = operations.ToArray();
            Optimize(allowMad);
            if (!TryAllocateRegisters(limit, out var allocation, out var components, out string? error))
            {
                if (operations.Count == original.Length)
                {
                    throw new InvalidDataException(error);
                }

                operations.Clear();
                operations.AddRange(original);
                if (!TryAllocateRegisters(limit, out allocation, out components, out error))
                {
                    throw new InvalidDataException(error);
                }
            }

            int LaneOffset(Reg reg) => components.Length != 0 && reg.Bank == Bank.Temp ? components[reg.Index] : 0;

            // A phi copy can become a self-move after allocation. Count slots
            // only after checking the actual register and each written channel.
            operations.RemoveAll(op =>
            {
                if (op is not
                    {
                        Opcode: Opcode.Mov, Saturate: false, Destination: { Bank: Bank.Temp } dst,
                        Sources: [{ Reg.Bank: Bank.Temp, Negate: false, Absolute: false } src]
                    } ||
                    allocation[dst.Index] != allocation[src.Reg.Index])
                {
                    return false;
                }

                for (int i = 0; i < 4; i++)
                {
                    int read = (src.Swizzle >> (2 * i) & 3) + LaneOffset(src.Reg);
                    if ((op.Mask & (1 << i)) != 0 && read != i + LaneOffset(dst))
                    {
                        return false;
                    }
                }
                return true;
            });

            var (layout, bits) = literals.Compact(operations.SelectMany(op => op.Sources)
                .Where(src => src.Reg.Bank == Bank.Const && src.Reg.Index >= uniformCount)
                .Select(src => src.Reg.Index - uniformCount));
            int constants = uniformCount + (bits.Count + 3) / 4;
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
            for (int i = 0; i < bits.Count; i += 4)
            {
                code.Add(5u << 24 | (uint)Opcode.Def);
                code.Add(Register(new Reg(Bank.Const, uniformCount + i / 4)) | 0xf0000);
                for (int j = i; j < i + 4; j++)
                {
                    code.Add(j < bits.Count ? unchecked((uint)bits[j]) : 0);
                }
            }
            if (operations.Any(op => op.Opcode == Opcode.Rep))
            {
                // D3D9 REP takes a static i# limit. Each dynamic exit emits BREAK.
                code.Add(5u << 24 | (uint)Opcode.DefI);
                code.Add(Register(new Reg(Bank.ConstInt, 0)) | 0xf0000);
                code.AddRange([255u, 0u, 0u, 0u]);
            }
            code.AddRange(declarations);

            Reg Physical(Reg reg) => reg.Bank switch
            {
                Bank.Temp => new(Bank.Temp, allocation[reg.Index]),
                Bank.Const when reg.Index >= uniformCount => new(Bank.Const, uniformCount + layout[reg.Index - uniformCount]),
                _ => reg
            };
            foreach (var op in operations)
            {
                int length = (op.Destination.HasValue ? 1 : 0) + op.Sources.Length;
                code.Add((uint)length << 24 | (uint)op.Control << 16 | (uint)op.Opcode);
                int shift = 0;
                if (op.Destination is Reg destination)
                {
                    shift = LaneOffset(destination);
                    uint writeMask = (uint)op.Mask << (16 + shift);
                    code.Add(Register(Physical(destination)) | writeMask | (op.Saturate ? 1u << 20 : 0));
                }

                foreach (var (reg, originalSwizzle, negate, absolute) in op.Sources)
                {
                    // Relocating a scalar write also moves the selected source
                    // lane for component-wise arithmetic. A dot reads the vector.
                    int lane = LaneOffset(reg);
                    int swizzle = lane != 0 ? lane * 0x55 : originalSwizzle;
                    if (shift != 0 && op.Opcode is not (Opcode.Dp3 or Opcode.Dp4))
                    {
                        swizzle = (swizzle & 3) * 0x55;
                    }

                    uint modifier = (absolute ? 11u : 0u) + (negate ? 1u : 0u);
                    code.Add(Register(Physical(reg)) | (uint)swizzle << 16 | modifier << 24);
                }
            }
            code.Add((uint)Opcode.End);
            return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(code)).ToArray();
        }
    }
}
