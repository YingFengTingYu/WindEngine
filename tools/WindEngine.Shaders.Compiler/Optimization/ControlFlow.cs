namespace WindEngine.Shaders.Compiler
{
    internal static class ControlFlow
    {
        // Validate the graph once before either emitter allocates registers. Keep
        // source order among reachable blocks, including back edges and phi inputs.
        internal static void Prepare(ShaderModule module)
        {
            Dictionary<int, BasicBlock> blocks = [];
            foreach (BasicBlock block in module.Blocks)
            {
                if (!blocks.TryAdd(block.Label, block))
                {
                    throw new InvalidDataException("Duplicate SPIR-V label.");
                }
            }

            HashSet<int> live = [];
            Stack<int> pending = new();
            pending.Push(module.Blocks[0].Label);
            while (pending.TryPop(out int label))
            {
                if (!live.Add(label))
                {
                    continue;
                }

                if (!blocks.TryGetValue(label, out var current))
                {
                    throw new InvalidDataException($"Missing SPIR-V block %{label}.");
                }

                foreach (int successor in current.Successors)
                {
                    pending.Push(successor);
                }
            }
            module.Blocks.RemoveAll(b => !live.Contains(b.Label));
            var predecessors = module.Blocks.ToDictionary(b => b.Label, _ => new HashSet<int>());
            foreach (var block in module.Blocks)
            {
                foreach (int target in block.Successors)
                {
                    predecessors[target].Add(block.Label);
                }
            }

            foreach (BasicBlock block in module.Blocks)
            {
                for (int i = 1; i < block.Instructions.Count; i++)
                {
                    var (op, args) = block.Instructions[i];
                    if (op == Op.LoopMerge && (args[0] == block.Label || args[0] == args[1] ||
                        !live.Contains(args[0]) || !live.Contains(args[1])))
                    {
                        throw new InvalidDataException("Unsupported SPIR-V loop without a reachable exit and latch.");
                    }

                    if (op != Op.Phi)
                    {
                        continue;
                    }

                    if (args.Length % 2 != 0)
                    {
                        throw new InvalidDataException("Incomplete SPIR-V phi input.");
                    }

                    HashSet<int> missing = new(predecessors[block.Label]);
                    List<int> inputs = [args[0], args[1]];
                    for (int j = 2; j < args.Length; j += 2)
                    {
                        int from = args[j + 1];
                        if (!blocks.TryGetValue(from, out var predecessor) || !predecessor.Successors.Contains(block.Label))
                        {
                            throw new InvalidDataException("Invalid SPIR-V phi predecessor.");
                        }

                        if (live.Contains(from))
                        {
                            if (!missing.Remove(from))
                            {
                                throw new InvalidDataException("Duplicate SPIR-V phi predecessor.");
                            }

                            inputs.AddRange([args[j], from]);
                        }
                    }
                    if (inputs.Count == 2 || missing.Count != 0)
                    {
                        throw new InvalidDataException("Missing SPIR-V phi input.");
                    }

                    if (inputs.Count != args.Length)
                    {
                        block.Instructions[i] = new(op, inputs.ToArray());
                    }
                }
            }
        }
    }
}
