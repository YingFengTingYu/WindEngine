namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        private const int Identity = 0xe4;
        private const int Reverse = 0x1b;

        private bool AllocateTemps(int limit, out int[] registers, out int[] components, out int failed)
        {
            LiveIntervals vectors = new(nextTemp), lanes = new(4 * nextTemp);
            int[] masks = new int[nextTemp];
            bool[] pinned = new bool[nextTemp];
            Stack<int> headers = new();
            for (int pc = 0; pc < operations.Count; pc++)
            {
                var op = operations[pc];
                bool texture = op.Opcode is Opcode.TexLd or Opcode.TexLdL;
                int read = op.Opcode switch
                {
                    Opcode.Dp3 => 7,
                    Opcode.Dp4 or Opcode.TexLdL => 15,
                    Opcode.TexLd => 3,
                    Opcode.Rcp or Opcode.Rsq or Opcode.Log or Opcode.Exp or Opcode.IfC or Opcode.BreakC => 1,
                    _ => op.Mask
                };
                foreach (var src in op.Sources)
                {
                    // XY -> WZ is a legal reversal on ps_2_0 unless combined
                    // with an RGB rotation. TEXLD requires unmodified UVs.
                    bool rotation = !vertex && major == 2 && src.Swizzle is 0xc9 or 0xd2;
                    if (rotation && op.Destination is { Bank: Bank.Temp } dst)
                    {
                        pinned[dst.Index] = true;
                    }

                    if (src.Reg.Bank != Bank.Temp)
                    {
                        continue;
                    }

                    int id = src.Reg.Index;
                    pinned[id] |= texture || rotation;
                    int mask = 0;
                    for (int lane = 0; lane < 4; lane++)
                    {
                        if ((read & (1 << lane)) != 0)
                        {
                            mask |= 1 << Channel(src, lane);
                        }
                    }
                    Touch(id, mask, pc, false);
                }
                // SM2/3 can overwrite a dying CMP operand or texture coordinate.
                if (op.Destination is { Bank: Bank.Temp } target)
                {
                    Touch(target.Index, op.Mask, pc, true);
                }

                if (op.Opcode == Opcode.Rep)
                {
                    headers.Push(pc);
                }

                if (op.Opcode == Opcode.EndRep)
                {
                    int header = headers.Pop();
                    vectors.ExtendLoop(header, pc);
                    lanes.ExtendLoop(header, pc);
                }
            }

            components = [];
            bool fits = vectors.TryAllocate(limit, out registers, out int used, out failed);
            if (fits && used <= 1)
            {
                return true;
            }

            // Spend the extra work only when packing can improve the result.
            int capacity = fits ? used - 1 : limit;
            int[] slots = new int[nextTemp], maps = new int[nextTemp];
            int[] until = Enumerable.Repeat(-1, 4 * capacity).ToArray();
            foreach (int id in Enumerable.Range(0, nextTemp).OrderBy(vectors.Start))
            {
                if (masks[id] == 0)
                {
                    continue;
                }

                bool assigned = false;
                for (int slot = 0; slot < capacity && !assigned; slot++)
                {
                    foreach (int map in Placements(pinned[id] ? 15 : masks[id]))
                    {
                        if (!Place(id, slot, map))
                        {
                            continue;
                        }

                        slots[id] = slot;
                        maps[id] = map;
                        assigned = true;
                        break;
                    }
                }
                if (!assigned)
                {
                    return fits;
                }
            }
            registers = slots;
            components = maps;
            return true;

            void Touch(int id, int mask, int pc, bool write)
            {
                vectors.Touch(id, pc, write);
                masks[id] |= mask;
                for (int i = 0; i < 4; i++)
                {
                    if ((mask & (1 << i)) != 0)
                    {
                        lanes.Touch(4 * id + i, pc, write);
                    }
                }
            }

            bool Place(int id, int slot, int map)
            {
                for (int i = 0; i < 4; i++)
                {
                    if ((masks[id] & (1 << i)) != 0 &&
                        until[4 * slot + Mapped(map, i)] >= lanes.Start(4 * id + i))
                    {
                        return false;
                    }
                }
                for (int i = 0; i < 4; i++)
                {
                    if ((masks[id] & (1 << i)) != 0)
                    {
                        until[4 * slot + Mapped(map, i)] = lanes.End(4 * id + i);
                    }
                }
                return true;
            }
        }

        private static int Mapped(int map, int lane) => map >> (2 * lane) & 3;

        private static ReadOnlySpan<int> Placements(int mask) => mask switch
        {
            1 => [0, 0x55, 0xaa, 0xff],
            3 => [Identity, Reverse],
            _ => [Identity]
        };
    }
}
