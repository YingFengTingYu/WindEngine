namespace WindEngine.Shaders.Compiler
{
    internal static class ControlFlow
    {
        // A scalar comparison can be consumed directly by a branch or select.
        // Only defer it within the same block and for a single use. Counting a
        // literal word that happens to match its ID just inhibits the fold.
        internal static Dictionary<int, Instruction> DirectComparisons(ShaderModule module, bool branches, bool selects)
        {
            Dictionary<int, int> occurrences = [];
            foreach (var instruction in module.Instructions)
            {
                foreach (int word in instruction.Args)
                {
                    occurrences[word] = occurrences.GetValueOrDefault(word) + 1;
                }
            }

            Dictionary<int, Instruction> result = [];
            foreach (var block in module.Blocks)
            {
                Dictionary<int, Instruction> comparisons = [];
                foreach (var instruction in block.Instructions)
                {
                    var args = instruction.Args;
                    if (branches && instruction.Op == Op.BranchConditional || selects && instruction.Op == Op.Select)
                    {
                        int id = args[instruction.Op == Op.Select ? 2 : 0];
                        if (comparisons.TryGetValue(id, out var comparison))
                        {
                            result.Add(id, comparison);
                        }

                        continue;
                    }
                    var op = NumericOps.FloatEquivalent(instruction.Op);
                    if (op is not (Op.FOrdEqual or Op.FOrdNotEqual or Op.FOrdLessThan or Op.FOrdGreaterThan or
                        Op.FOrdLessThanEqual or Op.FOrdGreaterThanEqual))
                    {
                        continue;
                    }

                    if (occurrences[args[1]] == 2 && module.Widths.GetValueOrDefault(args[0]) == 1)
                    {
                        comparisons.Add(args[1], instruction);
                    }
                }
            }
            return result;
        }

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
            if (module.Stage == ShaderStage.Fragment && module.Blocks.Count > 1)
            {
                FoldReturns(module, blocks);
            }
        }

        // Slang can lower a short series of early returns to separate stores
        // followed by a shared exit. If each arm only reads values and shuffles
        // lanes, a select tree avoids flow instructions and mutable outputs.
        private static void FoldReturns(ShaderModule module, Dictionary<int, BasicBlock> blocks)
        {
            var outputs = module.Variables.Where(v => v.Storage == 3).ToArray();
            if (outputs.Length != 1 || module.Blocks.Count > 16)
            {
                return;
            }

            var output = outputs[0];
            var start = module.Blocks[0];
            var flat = new BasicBlock(start.Label);
            flat.Instructions.Add(start.Instructions[0]);
            HashSet<int> visited = [];
            int synthetic = 0;
            if (!Visit(start, 0, out int color) || synthetic == 0 || visited.Count != module.Blocks.Count)
            {
                return;
            }

            flat.Instructions.Add(new(Op.Store, [output.Id, color]));
            flat.Instructions.Add(new(Op.Return, []));
            module.Blocks.Clear();
            module.Blocks.Add(flat);

            bool Visit(BasicBlock block, int depth, out int value)
            {
                value = 0;
                if (depth > 3 || !visited.Add(block.Label))
                {
                    return false;
                }

                foreach (Instruction inst in block.Instructions.Skip(1).SkipLast(1))
                {
                    if (value != 0)
                    {
                        return false;
                    }

                    if (inst.Op == Op.Store && inst.Args[0] == output.Id)
                    {
                        value = inst.Args[1];
                        continue;
                    }
                    if (inst.Op == Op.SelectionMerge && inst.Args[1] == 0)
                    {
                        continue;
                    }

                    if (inst.Op is Op.SelectionMerge or Op.LoopMerge or Op.Phi or Op.Store ||
                                            depth > 0 && inst.Op is not (Op.Load or Op.AccessChain or Op.CompositeConstruct or
                                                Op.CompositeExtract or Op.VectorShuffle or Op.CopyObject or Op.FOrdEqual or
                                                Op.FOrdNotEqual or Op.FOrdLessThan or Op.FOrdLessThanEqual or Op.FOrdGreaterThan or
                                                Op.FOrdGreaterThanEqual))
                    {
                        return false;
                    }

                    flat.Instructions.Add(inst);
                }
                var (terminator, args) = block.Instructions[^1];
                if (value != 0)
                {
                    if (terminator == Op.Return)
                    {
                        return true;
                    }

                    if (terminator != Op.Branch || blocks[args[0]].Instructions is not [_, { Op: Op.Return }])
                    {
                        return false;
                    }

                    visited.Add(args[0]);
                    return true;
                }
                if (terminator == Op.Switch && args.Length == 2)
                {
                    return Visit(blocks[args[1]], depth, out value);
                }

                if (terminator != Op.BranchConditional ||
                                    !Visit(blocks[args[1]], depth + 1, out int yes) ||
                                    !Visit(blocks[args[2]], depth + 1, out int no))
                {
                    return false;
                }

                // Negative IDs are private to this pass. SPIR-V IDs are positive.
                value = --synthetic;
                flat.Instructions.Add(new(Op.Select, [output.Type, value, args[0], yes, no]));
                return true;
            }
        }
    }
}
