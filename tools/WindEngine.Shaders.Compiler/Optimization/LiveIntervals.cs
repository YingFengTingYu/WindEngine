namespace WindEngine.Shaders.Compiler
{

    // All writes to a virtual register belong to the same interval. Only the
    // backend can opt specific scalar registers into component allocation.
    internal sealed class LiveIntervals(int count)
    {
        private readonly int[] start = Enumerable.Repeat(int.MaxValue, count).ToArray();
        private readonly int[] end = Enumerable.Repeat(-1, count).ToArray();

        // Arithmetic may overwrite a register on its last read. Sampling and
        // other instructions with aliasing restrictions keep a single instant.
        internal void Touch(int id, int pc, bool afterReads = false)
        {
            int time = pc * 2 + (afterReads ? 1 : 0);
            start[id] = Math.Min(start[id], time);
            end[id] = Math.Max(end[id], time);
        }

        internal void ExtendLoop(int header, int backEdge)
        {
            for (int i = 0; i < count; i++)
            {
                if (start[i] < 2 * header && end[i] >= 2 * header)
                {
                    end[i] = Math.Max(end[i], 2 * backEdge + 1);
                }
            }
        }

        internal int[] Allocate(string target, int limit, out int used)
        {
            if (!TryAllocate(limit, out var slots, out used, out int failed))
            {
                throw new InvalidDataException($"{target} register pressure exceeds {limit} vectors at instruction {failed}");
            }
            return slots;
        }

        internal bool TryAllocate(int limit, out int[] slots, out int used, out int failed) =>
            TryAllocate(limit, [], out slots, out _, out used, out failed);

        internal bool TryAllocate(int limit, ReadOnlySpan<bool> scalar, out int[] slots,
            out int[] components, out int used, out int failed)
        {
            slots = Enumerable.Repeat(-1, count).ToArray();
            components = scalar.IsEmpty ? [] : new int[count];
            int stride = scalar.IsEmpty ? 1 : 4;
            int[] until = Enumerable.Repeat(-1, limit * stride).ToArray();
            used = 0;
            foreach (int id in Enumerable.Range(0, count).OrderBy(i => start[i]))
            {
                if (end[id] < 0)
                {
                    continue;
                }

                int width = !scalar.IsEmpty && scalar[id] ? 1 : stride;
                int offset = 0;
                for (; offset < until.Length; offset += width)
                {
                    int lane = 0;
                    while (lane < width && until[offset + lane] < start[id])
                    {
                        lane++;
                    }

                    if (lane == width)
                    {
                        break;
                    }
                }
                if (offset == until.Length)
                {
                    failed = start[id] / 2;
                    return false;
                }
                until.AsSpan(offset, width).Fill(end[id]);
                slots[id] = offset / stride;
                if (!scalar.IsEmpty)
                {
                    components[id] = offset % stride;
                }

                used = Math.Max(used, slots[id] + 1);
            }
            failed = -1;
            return true;
        }
    }
}
