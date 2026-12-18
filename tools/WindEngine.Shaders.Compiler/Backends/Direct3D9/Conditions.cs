namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        private Lane[] Zero => [Literal(0)];
        private Lane[] One => [Literal(0x3f800000)];

        private Lane[] Compare(Op op, Lane[] x, Lane[] y)
        {
            // SLT/SGE are vertex instructions. Pixel CMP tests the sign of
            // src0, including equality on its nonnegative side.
            if (op is Op.FOrdEqual or Op.FOrdNotEqual)
            {
                var distance = Alu(Opcode.Abs, Sub(x, y));
                var equal = vertex ? Alu(Opcode.Sge, Zero, distance) :
                    Alu(Opcode.Cmp, Sub(Zero, distance), One, Zero);
                return op == Op.FOrdEqual ? equal : Sub(One, equal);
            }

            if (op is Op.FOrdGreaterThan or Op.FOrdLessThanEqual)
            {
                (x, y) = (y, x);
            }

            bool less = op is Op.FOrdLessThan or Op.FOrdGreaterThan;
            if (vertex)
            {
                return Alu(less ? Opcode.Slt : Opcode.Sge, x, y);
            }

            return less ? Alu(Opcode.Cmp, Sub(x, y), Zero, One) : Alu(Opcode.Cmp, Sub(x, y), One, Zero);
        }

        private Lane[] Select(Instruction test, Lane[] yes, Lane[] no)
        {
            Lane[] x = values[test.Args[2]], y = values[test.Args[3]];
            Op op = NumericOps.FloatEquivalent(test.Op);
            if (op is Op.FOrdEqual or Op.FOrdNotEqual)
            {
                var distance = Negate(Alu(Opcode.Abs, Sub(x, y)));
                return op == Op.FOrdEqual ? Alu(Opcode.Cmp, distance, yes, no) : Alu(Opcode.Cmp, distance, no, yes);
            }
            if (op is Op.FOrdGreaterThan or Op.FOrdLessThanEqual)
            {
                (x, y) = (y, x);
            }

            if (op is Op.FOrdLessThan or Op.FOrdGreaterThan)
            {
                (yes, no) = (no, yes);
            }

            return Alu(Opcode.Cmp, Sub(x, y), yes, no);
        }

        private Lane[] Select(Lane[] condition, Lane[] yes, Lane[] no)
        {
            if (yes.Length != no.Length || condition.Length != 1 && condition.Length != yes.Length)
            {
                throw new InvalidDataException("Incompatible D3D9 selection operands.");
            }

            if (vertex)
            {
                return Alu(Opcode.Mad, condition, Sub(yes, no), no);
            }

            return Alu(Opcode.Cmp, Sub(condition, [Literal(0x3f000000)]), yes, no);
        }

        private Lane[] Reduce(Opcode opcode, Lane[] lanes) =>
            lanes.Skip(1).Aggregate(new[] { lanes[0] }, (acc, lane) => Alu(opcode, acc, [lane]));
    }
}
