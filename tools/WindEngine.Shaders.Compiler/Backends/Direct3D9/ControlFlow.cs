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

        private void Lower(ShaderModule module)
        {
            structured = module.Blocks.Count > 1;
            if (structured)
            {
                phis.Bind(module, values, Temp, Vector);
                LowerRegion(module, FlowGraph.Build(module), 0, 0);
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

            Source src = Read(data);
            if (!vertex && major == 2 && (src.Reg.Bank != Bank.Temp || src.Swizzle != 0xe4))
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
        }

        private void LowerRegion(ShaderModule module, List<FlowGraph.Node> nodes, int depth, int loops)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case FlowGraph.Block block:
                        foreach (var instruction in block.Code.Instructions)
                        {
                            LowerInstruction(module, instruction);
                        }

                        break;
                    case FlowGraph.Edge edge:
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
                        break;
                    case FlowGraph.Break:
                        Flow(Opcode.Break);
                        break;
                    case FlowGraph.Selection selection:
                        if (depth >= 24)
                        {
                            throw new InvalidDataException("D3D9 branch nesting exceeds 24.");
                        }

                        var condition = values[selection.Condition];
                        if (condition.Length != 1)
                        {
                            throw new InvalidDataException("Expected scalar branch condition.");
                        }

                        if (major == 2)
                        {
                            // SM2 has no dynamic IF. The supported instructions are
                            // pure except stores and phi copies, which use this mask.
                            var previous = mask;
                            mask = previous == null ? condition : Alu(Opcode.Min, previous, condition);
                            LowerRegion(module, selection.True, depth + 1, loops);
                            var inverse = Sub(One, condition);
                            mask = previous == null ? inverse : Alu(Opcode.Min, previous, inverse);
                            LowerRegion(module, selection.False, depth + 1, loops);
                            mask = previous;
                        }
                        else
                        {
                            Source src = Read(condition);
                            if (src.Reg.Bank == Bank.Const)
                            {
                                src = Read(Vector(Materialize(condition).Reg, 1));
                            }

                            Flow(Opcode.IfC, 5, src, Read(Zero)); // if_ne
                            LowerRegion(module, selection.True, depth + 1, loops);
                            Flow(Opcode.Else);
                            LowerRegion(module, selection.False, depth + 1, loops);
                            Flow(Opcode.EndIf);
                        }
                        break;
                }
            }
        }
    }
}
