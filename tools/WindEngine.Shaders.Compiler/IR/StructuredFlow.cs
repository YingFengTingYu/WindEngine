namespace WindEngine.Shaders.Compiler
{
    // Structured targets cannot branch to arbitrary labels. Reconstruct structured
    // regions from the control-flow graph, independently of Slang's block order.
    internal sealed class StructuredFlow
    {
        internal abstract record Node;
        internal sealed record Block(BasicBlock Code) : Node;
        internal sealed record Edge(int From, int To) : Node;
        internal sealed record Selection(int Condition, List<Node> True, List<Node> False, int Control) : Node
        {
            internal bool Flatten => (Control & 1) != 0;
            internal bool DontFlatten => (Control & 2) != 0;
        }
        internal sealed record Loop(List<Node> Body) : Node;
        internal sealed record Break : Node;

        private readonly Dictionary<int, BasicBlock> blocks;
        private readonly Dictionary<int, int> exits = [];
        private readonly HashSet<int> emitted = [];

        private StructuredFlow(ShaderModule module)
        {
            blocks = module.Blocks.ToDictionary(b => b.Label);
            foreach (var block in module.Blocks)
            {
                foreach (var (op, args) in block.Instructions)
                {
                    if (op == Op.LoopMerge && !exits.TryAdd(block.Label, args[0]))
                    {
                        throw new InvalidDataException("Multiple SPIR-V loop merges in one block.");
                    }
                }
            }
        }

        internal static List<Node> Build(ShaderModule module)
        {
            var flow = new StructuredFlow(module);
            var result = new List<Node>();
            flow.Region(result, module.Blocks[0].Label, 0, 0, 0);
            if (flow.emitted.Count != module.Blocks.Count)
            {
                throw new InvalidDataException("SPIR-V graph contains an unstructured branch.");
            }

            return result;
        }

        private void Region(List<Node> result, int label, int stop, int loop, int depth, bool enteringLoop = false)
        {
            if (depth > 64)
            {
                throw new InvalidDataException("Excessive SPIR-V control-flow nesting.");
            }

            int exit = exits.GetValueOrDefault(loop);
            while (label != stop || enteringLoop)
            {
                if (label == exit)
                {
                    result.Add(new Break());
                    return;
                }
                if (label == loop && !enteringLoop || emitted.Contains(label))
                {
                    throw new InvalidDataException("Unstructured SPIR-V loop back edge.");
                }

                if (!enteringLoop && exits.TryGetValue(label, out int after))
                {
                    var loopBody = new List<Node>();
                    Region(loopBody, label, label, label, depth + 1, enteringLoop: true);
                    result.Add(new Loop(loopBody));
                    label = after;
                    continue;
                }
                enteringLoop = false;
                emitted.Add(label);
                var block = blocks[label];
                result.Add(new Block(block));
                if (block.Successors.Length == 0)
                {
                    if (stop != 0)
                    {
                        throw new InvalidDataException("Unstructured SPIR-V return inside a region.");
                    }

                    return;
                }
                if (block.Successors.Length == 1 || block.Successors[0] == block.Successors[1])
                {
                    int next = block.Successors[0];
                    result.Add(new Edge(label, next));
                    label = next;
                    continue;
                }
                int yes = block.Successors[0], no = block.Successors[1];
                int join = FindJoin(yes, no, stop, loop, exit);
                List<Node> Branch(int target)
                {
                    List<Node> nodes = [new Edge(label, target)];
                    Region(nodes, target, join, loop, depth + 1);
                    return nodes;
                }
                int control = block.Instructions[^2] is { Op: Op.SelectionMerge, Args: var args } ? args[1] : 0;
                result.Add(new Selection(block.Instructions[^1].Args[0], Branch(yes), Branch(no), control));
                label = join;
            }
        }

        // Contract inner loops to their merge and cut the enclosing loop's
        // back and break edges. The first common successor is the join, even
        // when an early return or continue bypasses OpSelectionMerge.
        private int FindJoin(int yes, int no, int stop, int loop, int exit)
        {
            int[] Next(int id) => exits.TryGetValue(id, out var after) ? [after] : blocks[id].Successors;
            HashSet<int> Reachable(int start)
            {
                HashSet<int> seen = [];
                Stack<int> pending = new();
                pending.Push(start);
                while (pending.TryPop(out int id))
                {
                    if (id == stop || id == loop || id == exit || !seen.Add(id))
                    {
                        continue;
                    }

                    foreach (int next in Next(id))
                    {
                        pending.Push(next);
                    }
                }
                return seen;
            }

            var common = Reachable(yes);
            common.IntersectWith(Reachable(no));
            if (common.Count == 0)
            {
                return stop;
            }

            HashSet<int> first = new(common);
            foreach (int id in common)
            {
                foreach (int next in Next(id))
                {
                    first.Remove(next);
                }
            }

            return first.Count == 1 ? first.First() : throw new InvalidDataException("Ambiguous SPIR-V selection merge.");
        }
    }
}
