namespace WindEngine.Shaders.Compiler
{

    // Targets track a whole vector or one component per interval.
    internal sealed class LiveIntervals(int count)
    {
        private readonly int[] start = Enumerable.Repeat(int.MaxValue, count).ToArray();
        private readonly int[] end = Enumerable.Repeat(-1, count).ToArray();

        // Targets opt into overwriting a register after its last read.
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

        internal int Start(int id) => start[id];
        internal int End(int id) => end[id];

        internal bool TryAllocate(int limit, out int[] slots, out int used, out int failed)
        {
            slots = Enumerable.Repeat(-1, count).ToArray();
            int[] until = Enumerable.Repeat(-1, limit).ToArray();
            used = 0;
            foreach (int id in Enumerable.Range(0, count).OrderBy(i => start[i]))
            {
                if (end[id] < 0)
                {
                    continue;
                }

                int slot = 0;
                while (slot < until.Length && until[slot] >= start[id])
                {
                    slot++;
                }

                if (slot == until.Length)
                {
                    failed = start[id] / 2;
                    return false;
                }
                until[slot] = end[id];
                slots[id] = slot;
                used = Math.Max(used, slot + 1);
            }
            failed = -1;
            return true;
        }
    }
}
