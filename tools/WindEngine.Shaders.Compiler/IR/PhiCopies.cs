namespace WindEngine.Shaders.Compiler
{
    // Phi operands belong to predecessor edges. Copy them in parallel, including
    // loop-carried swaps for which a sequential move would overwrite a source.
    internal sealed class PhiCopies<TReg, TLane> where TReg : struct where TLane : struct
    {
        private readonly Dictionary<(int From, int To), List<(TReg Dst, int Value)>> edges = [];

        internal void Bind(ShaderModule module, ShaderValues<TLane> values, Func<TReg> temp, Func<TReg, int, TLane[]> vector)
        {
            foreach (var block in module.Blocks)
            {
                foreach (var (op, a) in block.Instructions)
                {
                    if (op != Op.Phi)
                    {
                        continue;
                    }

                    if (!module.Widths.TryGetValue(a[0], out int width))
                    {
                        throw new InvalidDataException("Expected a scalar or vector SPIR-V phi.");
                    }

                    var dst = temp();
                    values.Add(a[1], vector(dst, width));
                    for (int i = 2; i < a.Length; i += 2)
                    {
                        var edge = (a[i + 1], block.Label);
                        if (!edges.TryGetValue(edge, out var moves))
                        {
                            edges[edge] = moves = [];
                        }

                        moves.Add((dst, a[i]));
                    }
                }
            }
        }

        internal bool Has(int from, int to) => edges.ContainsKey((from, to));

        internal void Copy(int from, int to, ShaderValues<TLane> values, Func<TLane, TReg> register,
            Func<TLane[], TLane[]> snapshot, Action<TReg, TLane[]> move)
        {
            if (!edges.TryGetValue((from, to), out var moves))
            {
                return;
            }

            List<(TReg Dst, TLane[] Source)> copies = [];
            foreach (var (dst, id) in moves)
            {
                var source = values[id];
                if (source.Any(v => moves.Any(m => EqualityComparer<TReg>.Default.Equals(m.Dst, register(v)))))
                {
                    source = snapshot(source);
                }

                copies.Add((dst, source));
            }
            foreach (var (dst, source) in copies)
            {
                move(dst, source);
            }
        }
    }
}
