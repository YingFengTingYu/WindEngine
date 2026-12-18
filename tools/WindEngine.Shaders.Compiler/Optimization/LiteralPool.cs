namespace WindEngine.Shaders.Compiler
{
    // Lowering assigns lanes before constant folding is finished. Drop unused
    // vectors at emission time, preserving swizzles and uniform register numbers.
    internal sealed class LiteralPool
    {
        private readonly Dictionary<int, int> indices = [];
        private readonly List<int> values = [];

        internal int Count => values.Count;

        internal int Intern(int bits)
        {
            if (!indices.TryGetValue(bits, out int index))
            {
                indices.Add(bits, index = values.Count);
                values.Add(bits);
            }
            return index;
        }

        internal (int[] Layout, List<int> Bits) Compact(IEnumerable<int> usedVectors)
        {
            var layout = Enumerable.Repeat(-1, (values.Count + 3) / 4).ToArray();
            foreach (int index in usedVectors)
            {
                layout[index] = 0;
            }

            List<int> bits = [];
            for (int i = 0; i < layout.Length; i++)
            {
                if (layout[i] < 0)
                {
                    continue;
                }

                layout[i] = bits.Count / 4;
                for (int j = 4 * i; j < 4 * i + 4 && j < values.Count; j++)
                {
                    bits.Add(values[j]);
                }
            }
            return (layout, bits);
        }
    }
}
