namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        // Single-use temporaries can be folded into their reader. Keep mutable
        // phi registers and partial definitions intact, and never move a
        // calculation across a branch or a write to one of its operands.
        private void Optimize(bool allowMad)
        {
            int[] definitions = Enumerable.Repeat(-1, nextTemp).ToArray();
            int[] uses = new int[nextTemp];
            for (int i = 0; i < operations.Count; i++)
            {
                var op = operations[i];
                if (op.Destination is { Bank: Bank.Temp } dst)
                {
                    definitions[dst.Index] = definitions[dst.Index] == -1 ? i : -2;
                }

                foreach (var src in op.Sources)
                {
                    if (src.Reg.Bank == Bank.Temp)
                    {
                        uses[src.Reg.Index]++;
                    }
                }
            }

            bool[] removed = new bool[operations.Count];
            for (int i = 0; i < operations.Count; i++)
            {
                var op = operations[i];
                bool move = op.Opcode == Opcode.Mov;
                if (!move && (op.Opcode != Opcode.Add || !allowMad))
                {
                    continue;
                }
                // ps_2_0 requires a single full, unmodified MOV to oC#.
                if (!vertex && major == 2 && op.Destination!.Value.Bank != Bank.Temp)
                {
                    continue;
                }

                for (int arg = 0; arg < op.Sources.Length; arg++)
                {
                    Source src = op.Sources[arg];
                    if (src.Reg.Bank != Bank.Temp || uses[src.Reg.Index] != 1)
                    {
                        continue;
                    }

                    int at = definitions[src.Reg.Index];
                    if (at < 0 || at >= i || removed[at])
                    {
                        continue;
                    }

                    var producer = operations[at];
                    if (!move && (producer.Opcode != Opcode.Mul || producer.Saturate) || src.Absolute || move && src.Negate ||
                        !CanDelay(producer, at, i))
                    {
                        continue;
                    }

                    var sources = Remap(producer, src.Swizzle, op.Mask);
                    if (sources == null)
                    {
                        continue;
                    }

                    if (move)
                    {
                        operations[i] = producer with
                        {
                            Destination = op.Destination,
                            Mask = op.Mask,
                            Sources = sources,
                            Saturate = producer.Saturate || op.Saturate
                        };
                    }
                    else
                    {
                        if (src.Negate)
                        {
                            sources[0] = sources[0] with { Negate = !sources[0].Negate };
                        }

                        Source addend = op.Sources[1 - arg];
                        if (Conflicts(addend, sources))
                        {
                            continue;
                        }

                        operations[i] = op with { Opcode = Opcode.Mad, Sources = [.. sources, addend] };
                    }
                    removed[at] = true;
                    break;
                }
            }

            int index = 0;
            operations.RemoveAll(_ => removed[index++]);
            DistributeArithmetic();
        }

        // A vector assembled by N partial MOVs and consumed once by a
        // component-wise ALU can often be computed with N masked ALUs.
        // Keep the original vector if any of the new reads conflict.
        private void DistributeArithmetic()
        {
            int[] reads = new int[nextTemp], writes = new int[nextTemp];
            foreach (var op in operations)
            {
                if (op.Destination is { Bank: Bank.Temp } dst)
                {
                    writes[dst.Index]++;
                }

                foreach (var source in op.Sources)
                {
                    if (source.Reg.Bank == Bank.Temp)
                    {
                        reads[source.Reg.Index]++;
                    }
                }
            }

            int count = 0;
            for (int i = 0; i < operations.Count; i++)
            {
                Operation op = operations[i];
                if (op.Opcode is Opcode.Mul or Opcode.Add && (TryDistribute(op, 0) || TryDistribute(op, 1)))
                {
                    continue;
                }

                operations[count++] = op;
            }
            operations.RemoveRange(count, operations.Count - count);

            bool TryDistribute(Operation op, int arg)
            {
                Source value = op.Sources[arg], other = op.Sources[1 - arg];
                if (value is not { Reg.Bank: Bank.Temp, Swizzle: 0xe4, Absolute: false } ||
                    value.Reg == op.Destination || other.Reg == op.Destination || reads[value.Reg.Index] != 1)
                {
                    return false;
                }

                int n = writes[value.Reg.Index];
                if (n is < 2 or > 4 || count < n)
                {
                    return false;
                }

                int remaining = op.Mask;
                for (int k = count - n; k < count; k++)
                {
                    var mov = operations[k];
                    if (mov.Opcode != Opcode.Mov || mov.Destination != value.Reg || mov.Saturate ||
                        (mov.Mask & remaining) != mov.Mask || mov.Sources[0].Reg == value.Reg ||
                        mov.Sources[0].Reg == op.Destination || Conflicts(mov.Sources[0], [other]))
                    {
                        return false;
                    }

                    remaining &= ~mov.Mask;
                }
                if (remaining != 0)
                {
                    return false;
                }

                for (int k = count - n; k < count; k++)
                {
                    var mov = operations[k];
                    var part = mov.Sources[0];
                    if (value.Negate)
                    {
                        part = part with { Negate = !part.Negate };
                    }

                    operations[k] = op with
                    {
                        Mask = mov.Mask,
                        Sources = arg == 0 ? [part, other] : [other, part]
                    };
                }
                return true;
            }
        }

        private bool CanDelay(Operation op, int from, int to)
        {
            for (int j = from + 1; j < to; j++)
            {
                if (operations[j].Destination is not Reg dst || op.Sources.Any(s => s.Reg == dst))
                {
                    return false;
                }
            }
            return true;
        }

        private bool Conflicts(Source source, IEnumerable<Source> previous)
        {
            if (source.Reg.Bank is not (Bank.Const or Bank.Input or Bank.Texture))
            {
                return false;
            }

            int reads = 0;
            foreach (var other in previous)
            {
                if (other.Reg.Bank != source.Reg.Bank)
                {
                    continue;
                }

                if (other.Reg != source.Reg)
                {
                    return true;
                }

                if (source.Reg.Bank != Bank.Const)
                {
                    continue;
                }
                // SM2 permits two c# reads total, even for the same register.
                reads++;
                if (major == 2 && reads >= 2 || other.Absolute != source.Absolute)
                {
                    return true;
                }
            }
            return false;
        }

        // Change the write mask of an arithmetic producer and compose its source
        // swizzles with the user's MOV or ADD. Dot products and scalar ALU
        // instructions broadcast a single result regardless of destination lane.
        private Source[]? Remap(Operation producer, int swizzle, int mask)
        {
            for (int i = 0; i < 4; i++)
            {
                int lane = (swizzle >> (2 * i)) & 3;
                if ((mask & (1 << i)) != 0 && (producer.Mask & (1 << lane)) == 0)
                {
                    return null;
                }
            }
            switch (producer.Opcode)
            {
                case Opcode.Rcp or Opcode.Rsq or Opcode.Log or Opcode.Exp or Opcode.Dp3 or Opcode.Dp4:
                    return producer.Sources.ToArray();
                case Opcode.Mov or Opcode.Add or Opcode.Mul or Opcode.Mad or Opcode.Min or Opcode.Max or
                    Opcode.Slt or Opcode.Sge or Opcode.Frc or Opcode.Abs or Opcode.Cmp:
                    break;
                default:
                    return null;
            }

            var result = new Source[producer.Sources.Length];
            for (int arg = 0; arg < result.Length; arg++)
            {
                var source = producer.Sources[arg];
                int combined = 0;
                for (int i = 0; i < 4; i++)
                {
                    int lane = (swizzle >> (2 * i)) & 3;
                    combined |= ((source.Swizzle >> (2 * lane)) & 3) << (2 * i);
                }
                result[arg] = source with { Swizzle = combined };
                if (!TrySwizzle(ref result[arg], mask))
                {
                    return null;
                }
            }
            return result;
        }
    }
}
