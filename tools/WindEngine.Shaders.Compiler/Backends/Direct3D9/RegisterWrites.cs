namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        // Physical allocation can put unrelated scalar definitions into the
        // same register. Only now can their write masks be combined safely.
        private void AssignRegisters(int[] allocation, int[] components)
        {
            Reg Physical(Reg reg) => reg.Bank == Bank.Temp ? new(Bank.Temp, allocation[reg.Index]) : reg;
            int Map(Reg reg) => components.Length != 0 && reg.Bank == Bank.Temp ? components[reg.Index] : Identity;

            int written = 0;
            for (int i = 0; i < operations.Count; i++)
            {
                var op = operations[i];
                int output = Identity;
                if (op.Destination is Reg dst)
                {
                    output = Map(dst);
                    int mask = output switch
                    {
                        Identity => op.Mask,
                        Reverse => ((op.Mask & 1) << 3) | ((op.Mask & 2) << 1),
                        _ => 1 << Mapped(output, 0)
                    };
                    op = op with { Destination = Physical(dst), Mask = mask };
                }
                for (int j = 0; j < op.Sources.Length; j++)
                {
                    var source = op.Sources[j];
                    int swizzle = source.Swizzle;
                    int input = Map(source.Reg);
                    // Component-wise ALU operations follow the output lane.
                    // Dot products consume the same vector in any output lane.
                    if (output != Identity && op.Opcode is not (Opcode.Dp3 or Opcode.Dp4))
                    {
                        swizzle = output == Reverse ? ReverseChannels(swizzle) : (swizzle & 3) * 0x55;
                    }
                    if (input != Identity)
                    {
                        swizzle = input == Reverse ? swizzle ^ 0xff : input;
                    }

                    op.Sources[j] = source with { Reg = Physical(source.Reg), Swizzle = swizzle };
                }

                if (written != 0 && Combine(operations[written - 1], op) is { } combined)
                {
                    op = combined;
                    written--;
                }

                // Identity lanes of a phi copy need no instruction.
                if (op is
                    {
                        Opcode: Opcode.Mov, Saturate: false, Destination: { Bank: Bank.Temp } target,
                        Sources: [{ Negate: false, Absolute: false } src]
                    } && target == src.Reg)
                {
                    int mask = op.Mask;
                    for (int lane = 0; lane < 4; lane++)
                    {
                        if (Channel(src, lane) == lane)
                        {
                            mask &= ~(1 << lane);
                        }
                    }
                    if (mask == 0)
                    {
                        continue;
                    }

                    op = op with { Mask = mask };
                }
                operations[written++] = op;
            }
            operations.RemoveRange(written, operations.Count - written);
        }

        private static int Channel(Source source, int lane) => Mapped(source.Swizzle, lane);

        private static int ReverseChannels(int swizzle) =>
            (swizzle & 3) << 6 | (swizzle & 12) << 2 | (swizzle & 48) >> 2 | (swizzle & 192) >> 6;

        private Operation? Combine(Operation a, Operation b)
        {
            if (a.Destination != b.Destination || a.Opcode != b.Opcode || a.Saturate != b.Saturate ||
                a.Opcode is not (Opcode.Mov or Opcode.Add or Opcode.Mul or Opcode.Mad or Opcode.Min or Opcode.Max or
                    Opcode.Slt or Opcode.Sge or Opcode.Frc or Opcode.Abs or Opcode.Cmp))
            {
                return null;
            }

            // A phi exchange can become a sequence of in-place MOVs. Compose
            // their permutations, preserving reads of newly written lanes.
            bool permutation = a.Opcode == Opcode.Mov && !a.Saturate &&
                a.Sources[0].Reg == a.Destination && b.Sources[0].Reg == b.Destination &&
                !a.Sources[0].Negate && !a.Sources[0].Absolute;
            if (!permutation && (a.Mask & b.Mask) != 0)
            {
                return null;
            }

            bool swap = a.Opcode is Opcode.Add or Opcode.Mul or Opcode.Mad &&
                a.Sources[0].Reg != b.Sources[0].Reg;
            int mask = a.Mask | b.Mask;
            Source[] sources = new Source[a.Sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                Source first = a.Sources[i], second = b.Sources[swap && i < 2 ? 1 - i : i];
                if (first.Reg != second.Reg || first.Negate != second.Negate || first.Absolute != second.Absolute)
                {
                    return null;
                }

                int swizzle = first.Swizzle;
                for (int j = 0; j < 4; j++)
                {
                    if ((b.Mask & (1 << j)) == 0)
                    {
                        continue;
                    }

                    int lane = Channel(second, j);
                    if (second.Reg == a.Destination && (a.Mask & (1 << lane)) != 0)
                    {
                        if (!permutation)
                        {
                            return null;
                        }

                        lane = Channel(first, lane);
                    }
                    swizzle = (swizzle & ~(3 << (2 * j))) | lane << (2 * j);
                }
                sources[i] = first with { Swizzle = swizzle };
                if (!TrySwizzle(ref sources[i], mask))
                {
                    return null;
                }
            }
            return a with { Mask = mask, Sources = sources };
        }
    }
}
