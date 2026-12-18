namespace WindEngine.Shaders.Compiler
{

    // Virtual temporaries are whole vectors. A masked write is a use of the same
    // register, so disjoint component writes cannot accidentally alias another value.
    internal sealed class LiveIntervals(int count)
    {
        private readonly int[] start = Enumerable.Repeat(int.MaxValue, count).ToArray();
        private readonly int[] end = Enumerable.Repeat(-1, count).ToArray();

        internal void Touch(int id, int pc)
        {
            start[id] = Math.Min(start[id], pc);
            end[id] = Math.Max(end[id], pc);
        }

        internal void ExtendLoop(int header, int backEdge)
        {
            for (int i = 0; i < count; i++)
            {
                if (start[i] < header && end[i] >= header)
                {
                    end[i] = Math.Max(end[i], backEdge);
                }
            }
        }

        internal int[] Allocate(string target, int limit, out int used)
        {
            int[] slots = Enumerable.Repeat(-1, count).ToArray();
            int[] until = Enumerable.Repeat(-1, limit).ToArray();
            used = 0;
            foreach (int id in Enumerable.Range(0, count).OrderBy(i => start[i]))
            {
                if (end[id] < 0)
                {
                    continue;
                }

                int slot = Array.FindIndex(until, stop => stop < start[id]);
                if (slot < 0)
                {
                    throw new InvalidDataException($"{target} register pressure exceeds {limit} vectors at instruction {start[id]}");
                }

                until[slot] = end[id];
                slots[id] = slot;
                used = Math.Max(used, slot + 1);
            }
            return slots;
        }
    }
}
