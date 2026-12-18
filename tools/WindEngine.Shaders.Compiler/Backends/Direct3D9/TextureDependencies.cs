namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        // ps_2_0 tracks the highest dependency order seen by each r#, across
        // all lanes and even across full overwrites. An untouched register is
        // -1. Reading t# into a fresh r# starts at 0, reading r# starts at 1.
        private const int MaxTextureOrder = 3;

        private static int InputOrder(Operation op, int[] registers, int[] orders)
        {
            int order = -1;
            foreach (var src in op.Sources)
            {
                if (src.Reg.Bank == Bank.Temp)
                {
                    order = Math.Max(order, orders[registers[src.Reg.Index]]);
                }
            }
            return order;
        }

        private static int WriteOrder(Operation op, int input, int previous) =>
            Math.Max(0, Math.Max(input, previous) + (op.Opcode == Opcode.TexLd ? 1 : 0));

        private bool TextureOrdersFit(int[] registers, int limit)
        {
            int[] orders = Enumerable.Repeat(-1, limit).ToArray();
            foreach (var op in operations)
            {
                if (op.Destination is not { Bank: Bank.Temp } dst)
                {
                    continue;
                }

                int r = registers[dst.Index];
                orders[r] = WriteOrder(op, InputOrder(op, registers, orders), orders[r]);
                if (orders[r] > MaxTextureOrder)
                {
                    return false;
                }
            }
            return true;
        }

        // The normal allocator minimizes register count. If reuse creates
        // an illegal dependency, retry the straight-line ps_2_0 program with
        // whole registers. Propagate each sampler's remaining budget back to
        // its sources so independent chains can start in clean registers.
        private bool TryAllocateTextureTemps(int limit, out int[] registers, out string? error)
        {
            registers = [];
            error = "ps_2_0 exceeds third-order dependent texture reads. Shorten the sampling chain or use ps_3_0.";
            int[] last = Enumerable.Repeat(-1, nextTemp).ToArray();
            int[] budget = Enumerable.Repeat(MaxTextureOrder, nextTemp).ToArray();
            for (int i = operations.Count - 1; i >= 0; i--)
            {
                var op = operations[i];
                int allowed = MaxTextureOrder;
                if (op.Destination is { Bank: Bank.Temp } dst)
                {
                    last[dst.Index] = Math.Max(last[dst.Index], i);
                    if (op.Opcode == Opcode.TexLd)
                    {
                        budget[dst.Index]--;
                    }

                    allowed = budget[dst.Index];
                    if (allowed < -1 || allowed < 0 && op.Opcode != Opcode.TexLd)
                    {
                        return false;
                    }
                }
                foreach (var src in op.Sources)
                {
                    if (src.Reg.Bank != Bank.Temp)
                    {
                        continue;
                    }

                    int id = src.Reg.Index;
                    last[id] = Math.Max(last[id], i);
                    if (allowed < 0)
                    {
                        return false;
                    }

                    budget[id] = Math.Min(budget[id], allowed);
                }
            }

            registers = Enumerable.Repeat(-1, nextTemp).ToArray();
            int[] orders = Enumerable.Repeat(-1, limit).ToArray();
            int[] until = Enumerable.Repeat(-1, limit).ToArray();
            for (int i = 0; i < operations.Count; i++)
            {
                var op = operations[i];
                if (op.Destination is not { Bank: Bank.Temp } dst)
                {
                    continue;
                }

                int id = dst.Index;
                int input = InputOrder(op, registers, orders);
                int r = registers[id];
                if (r < 0)
                {
                    int best = int.MaxValue;
                    for (int k = 0; k < limit; k++)
                    {
                        // Like the SM2 TEXLD r0, r0, s0 idiom, a dying
                        // coordinate can be replaced by the sampled color.
                        if (until[k] > i || until[k] == i && op.Opcode == Opcode.Cmp ||
                            orders[k] > budget[id])
                        {
                            continue;
                        }
                        // Reuse similar histories, reserving untouched slots
                        // for direct samples followed by three further reads.
                        int cost = Math.Abs(orders[k] - Math.Max(0, input));
                        if (cost < best)
                        {
                            best = cost;
                            r = k;
                        }
                    }
                    if (r < 0)
                    {
                        error = $"ps_2_0 cannot fit the texture dependencies in {limit} temporary registers. Reduce simultaneous values or use ps_3_0.";
                        return false;
                    }
                    registers[id] = r;
                    until[r] = last[id];
                }
                orders[r] = WriteOrder(op, input, orders[r]);
                if (orders[r] > MaxTextureOrder)
                {
                    return false;
                }
            }
            error = null;
            return true;
        }
    }
}
