using FlowGraph = WindEngine.Shaders.Compiler.StructuredFlow;

namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        private readonly PhiCopies<Reg, Lane> phis = new();
        private readonly Dictionary<Reg, Reg> pending = [];
        private readonly HashSet<Reg> assigned = [];
        private Lane[]? mask;
        private bool structured;
        private Dictionary<int, Instruction> directComparisons = [];

        private readonly HashSet<FlowGraph.Selection> flatten;
        private int dependentSamples;

        private void Lower(ShaderModule module, List<FlowGraph.Node>? graph)
        {
            structured = graph != null;
            directComparisons = ControlFlow.DirectComparisons(module, branches: major == 3 || !vertex, selects: !vertex);
            if (graph != null)
            {
                phis.Bind(module, values, Temp, Vector);
                LowerRegion(module, graph, 0, 0);
                foreach (var output in outputs.Values)
                {
                    if (!pending.TryGetValue(output.Register, out var value))
                    {
                        throw new InvalidDataException("Unwritten D3D9 shader output.");
                    }

                    WriteOutput(output.Register, Vector(value, output.Width));
                }
            }
            else
            {
                foreach (var instruction in module.Instructions)
                {
                    LowerInstruction(module, instruction);
                }
            }

            if (!vertex && major == 2 && outputs.Values.Any(output => output.Register.Index >= outputs.Count))
            {
                throw new InvalidDataException("ps_2_0 requires consecutive color outputs starting at oC0.");
            }

            var primary = new Reg(vertex ? major == 3 ? Bank.Output : Bank.Position : Bank.ColorOut, 0);
            if (!assigned.Contains(primary) || outputs.Values.Any(output => !assigned.Contains(output.Register)))
            {
                throw new InvalidDataException("Missing D3D9 shader output.");
            }
        }

        private void Store(int id, Lane[] data)
        {
            if (!outputs.TryGetValue(id, out var output) || data.Length != output.Width)
            {
                throw new InvalidDataException("Invalid D3D9 output type.");
            }

            if (!structured)
            {
                WriteOutput(output.Register, data);
                return;
            }

            // One final write per output. Slang may lower early returns to
            // separate stores, and SM2 color outputs cannot be partial writes.
            if (!pending.TryGetValue(output.Register, out var reg))
            {
                pending.Add(output.Register, reg = Temp());
            }

            Assign(reg, data);
        }

        private void WriteOutput(Reg dst, Lane[] data)
        {
            if (!assigned.Add(dst))
            {
                throw new InvalidDataException("Duplicate D3D9 output write.");
            }

            // The sprite declaration binds POSITION0 and TEXCOORD0 as
            // D3DDECLTYPE_FLOAT2. Vertex fetch supplies the exact z=0, w=1.
            if (vertex && data.Length == 4 &&
                data[0] is { Reg: { Bank: Bank.Input, Index: 0 or 1 } input, Component: 0, Negate: false, Absolute: false } &&
                data[1] == new Lane(input, 1) && expressions.Is([data[2]], 0) && expressions.Is([data[3]], 0x3f800000))
            {
                Emit(Opcode.Mov, dst, 15, new Source(input));
                return;
            }

            // SM3 allows each producer to write its own component mask.
            if (major == 3)
            {
                Move(dst, data);
                return;
            }
            Source src = Read(data);
            // ps_2_0 permits an unmodified v# or c# directly in the output MOV.
            if (!vertex && (src.Swizzle != 0xe4 || src.Negate || src.Absolute))
            {
                src = Materialize(data);
            }

            Emit(Opcode.Mov, dst, Mask(data.Length), src);
        }

        private void Assign(Reg reg, Lane[] data)
        {
            if (!assigned.Add(reg) && mask != null)
            {
                data = Select(mask, data, Vector(reg, data.Length));
            }

            Move(reg, data);
            // A phi edge or output assignment invalidates aliases of this register.
            BeginBlock();
        }

        private void BeginBlock()
        {
            expressions.BeginBlock();
            materialized.Clear();
        }

        private void EmitIf(int condition)
        {
            Lane[] x, y;
            int control;
            if (directComparisons.TryGetValue(condition, out var compare))
            {
                x = values[compare.Args[2]];
                y = values[compare.Args[3]];
                control = NumericOps.FloatEquivalent(compare.Op) switch
                {
                    Op.FOrdGreaterThan => 1,
                    Op.FOrdEqual => 2,
                    Op.FOrdGreaterThanEqual => 3,
                    Op.FOrdLessThan => 4,
                    Op.FOrdNotEqual => 5,
                    Op.FOrdLessThanEqual => 6,
                    _ => throw new InvalidDataException("Unsupported SM3 comparison.")
                };
            }
            else
            {
                x = values[condition];
                y = Zero;
                control = 5;
            }
            if (x.Length != 1 || y.Length != 1)
            {
                throw new InvalidDataException("Expected scalar branch operands.");
            }

            Source left = Read(x), right = Read(y);
            if (Conflicts(right, [left]))
            {
                left = Read(Vector(Materialize(x).Reg, 1));
            }

            Flow(Opcode.IfC, control, left, right);
        }

        // A flattened diamond with no stores has no mutable state to mask.
        // Compute each arm once and select the two incoming SSA values directly.
        private bool TrySelectPhi(ShaderModule module, FlowGraph.Selection selection)
        {
            static bool Simple(List<FlowGraph.Node> arm) => arm is [FlowGraph.Edge] ||
                arm is [FlowGraph.Edge, FlowGraph.Block block, FlowGraph.Edge] &&
                !block.Code.Instructions.Any(i => i.Op is Op.Store or Op.Phi or Op.LoopMerge);

            if (!Simple(selection.True) || !Simple(selection.False) ||
                selection.True[^1] is not FlowGraph.Edge yes || selection.False[^1] is not FlowGraph.Edge no ||
                yes.To != no.To || yes.From == no.From)
            {
                return false;
            }

            var join = module.Blocks.First(b => b.Label == yes.To);
            var merges = join.Instructions.Where(i => i.Op == Op.Phi).ToArray();
            if (merges.Length == 0 || merges.Any(i => i.Args.Length != 6))
            {
                return false;
            }

            void EmitArm(List<FlowGraph.Node> arm)
            {
                if (arm.Count == 3)
                {
                    BeginBlock();
                    foreach (var inst in ((FlowGraph.Block)arm[1]).Code.Instructions)
                    {
                        LowerInstruction(module, inst);
                    }
                }
            }
            EmitArm(selection.True);
            EmitArm(selection.False);
            BeginBlock();
            foreach (var merge in merges)
            {
                var args = merge.Args;
                var left = values[args[3] == yes.From ? args[2] : args[4]];
                var right = values[args[3] == no.From ? args[2] : args[4]];
                var result = directComparisons.TryGetValue(selection.Condition, out var test)
                    ? Select(test, left, right) : Select(values[selection.Condition], left, right);
                values.Replace(args[1], result);
            }
            return true;
        }

        private void LowerRegion(ShaderModule module, List<FlowGraph.Node> nodes, int depth, int loops)
        {
            foreach (var node in nodes)
            {
                int samplesBefore = dependentSamples;
                switch (node)
                {
                    case FlowGraph.Block block:
                        BeginBlock();
                        foreach (var instruction in block.Code.Instructions)
                        {
                            LowerInstruction(module, instruction);
                        }

                        break;
                    case FlowGraph.Edge edge:
                        BeginBlock();
                        phis.Copy(edge.From, edge.To, values, lane => lane.Reg,
                            source => Vector(Materialize(source).Reg, source.Length), Assign);
                        break;
                    case FlowGraph.Loop loop:
                        if (major != 3 || loops >= 4)
                        {
                            throw new InvalidDataException("Dynamic D3D9 loops require SM3 and at most four nested loops.");
                        }

                        Flow(Opcode.Rep, 0, new Source(new Reg(Bank.ConstInt, 0)));
                        LowerRegion(module, loop.Body, depth, loops + 1);
                        Flow(Opcode.EndRep);
                        if (dependentSamples != samplesBefore)
                        {
                            throw new InvalidDataException("ps_3_0 cannot infer gradients from computed coordinates in a dynamic loop. Use SampleLevel or sample outside the loop.");
                        }
                        break;
                    case FlowGraph.Break:
                        Flow(Opcode.Break);
                        break;
                    case FlowGraph.Selection selection:
                        if (depth >= 24)
                        {
                            throw new InvalidDataException("D3D9 branch nesting exceeds 24.");
                        }

                        if (major == 2 || flatten.Contains(selection))
                        {
                            if (!vertex && TrySelectPhi(module, selection))
                            {
                                break;
                            }

                            var condition = directComparisons.TryGetValue(selection.Condition, out var compare)
                                ? Compare(NumericOps.FloatEquivalent(compare.Op), values[compare.Args[2]], values[compare.Args[3]])
                                : values[selection.Condition];
                            if (condition.Length != 1)
                            {
                                throw new InvalidDataException("Expected scalar branch condition.");
                            }

                            var previous = mask;
                            mask = previous == null ? condition : Alu(Opcode.Min, previous, condition);
                            LowerRegion(module, selection.True, depth + 1, loops);
                            BeginBlock();
                            var inverse = Sub(One, condition);
                            mask = previous == null ? inverse : Alu(Opcode.Min, previous, inverse);
                            LowerRegion(module, selection.False, depth + 1, loops);
                            mask = previous;
                        }
                        else
                        {
                            EmitIf(selection.Condition);
                            LowerRegion(module, selection.True, depth + 1, loops);
                            Flow(Opcode.Else);
                            BeginBlock();
                            LowerRegion(module, selection.False, depth + 1, loops);
                            Flow(Opcode.EndIf);
                            if (dependentSamples != samplesBefore || selection.Flatten && loops == 0)
                            {
                                // All enclosing dynamic branches must be flattened.
                                // A forced [branch] must preserve its execution mask.
                                if (selection.DontFlatten)
                                {
                                    throw new InvalidDataException("ps_3_0 cannot infer gradients from computed coordinates inside [branch]. Use SampleLevel, sample before the branch or remove [branch].");
                                }
                                flatten.Add(selection);
                            }
                        }
                        break;
                }
            }
        }
    }
}
