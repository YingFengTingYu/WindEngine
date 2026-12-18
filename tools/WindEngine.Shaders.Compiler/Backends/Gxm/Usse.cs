namespace WindEngine.Shaders.Compiler.Gxm
{

    // Vector lowering and live interval allocation. TEMP indices are virtual
    // until Assemble assigns slots and evaluates the delayed instruction words.
    public sealed partial class GxpCompiler
    {
        private readonly record struct Reg(Bank Bank, int Index);
        private readonly record struct Lane(Reg Reg, int Component);
        private static Reg Pa(int i) => new(Bank.Primary, i);
        private static Reg Sa(int i) => new(Bank.Secondary, i);
        private static Reg Output(int i) => new(Bank.Output, i);
        private static Lane[] Vector(Reg r, int count = 4) =>
            Enumerable.Range(0, count).Select(i => new Lane(r, i)).ToArray();
        private static Lane[] Splat(Lane lane, int count) => Enumerable.Repeat(lane, count).ToArray();
        private static Lane[] Expand(Lane[] value, int count) => value.Length == count ? value :
            value.Length == 1 ? Splat(value[0], count) : throw new InvalidDataException("Incompatible vector sizes");

        private sealed record Word(Func<ulong> Encode, Reg[] Registers, int? Target = null);
        private readonly List<Word> words = [];
        private readonly Dictionary<int, int> labels = [];
        private int[] allocation = [];
        private int nextTemp;
        private int tempCount;
        private int synthetic;
        private Reg Temp() => new(Bank.Temp, nextTemp++);

        private int Number(Reg r) => r.Bank == Bank.Temp ? allocation[r.Index] * 4 : r.Index;
        private PhysicalReg Physical(Reg r) => new(r.Bank, Number(r));

        private void Emit(Func<ulong> encode, params Reg[] registers) => words.Add(new(encode, registers));
        private void Mark(int label) => labels.Add(label, words.Count);
        private void Jump(int target, Predicate predicate = Predicate.Always)
        {
            int pc = words.Count;
            words.Add(new(() => Usse.Branch(labels[target] - pc, predicate), [], target));
        }

        // A live interval crossing a loop header must stay resident until every
        // back edge, even when its last textual use occurs early in the body.
        private ulong[] Assemble()
        {
            var intervals = new LiveIntervals(nextTemp);
            for (int pc = 0; pc < words.Count; pc++)
            {
                foreach (Reg r in words[pc].Registers)
                {
                    if (r.Bank == Bank.Temp)
                    {
                        intervals.Touch(r.Index, pc);
                    }
                }
            }

            for (int pc = 0; pc < words.Count; pc++)
            {
                if (words[pc].Target is int label && labels[label] < pc)
                {
                    intervals.ExtendLoop(labels[label], pc);
                }
            }

            // V32NMAD aliases the last eight scalar TEMP addresses to GPI.
            allocation = intervals.Allocate("GXP", 30, out int vectors);
            tempCount = vectors * 4;
            return words.Select(w => w.Encode()).ToArray();
        }

        private void Arithmetic(Reg dst, int mask, Alu op, Reg a, int swizzle, Reg b, int pattern,
            Modifier modifier = Modifier.None, Predicate pred = Predicate.Always) =>
            Emit(() => Usse.Arithmetic(Physical(dst), mask, op, Physical(a), swizzle, Physical(b), pattern, modifier, pred),
                dst, a, b);

        private void Move(Reg dst, Lane[] value, Predicate predicate = Predicate.Always, int first = 0)
        {
            foreach (var r in value.Select(v => v.Reg).Distinct())
            {
                int swizzle = 0, mask = 0;
                for (int i = 0; i < value.Length; i++)
                {
                    if (value[i].Reg == r)
                    {
                        swizzle |= value[i].Component << (3 * (first + i));
                        mask |= 1 << (first + i);
                    }
                }

                Arithmetic(dst, mask, Alu.Add, r, swizzle, zero.Reg, zero.Component, pred: predicate);
            }
        }

        private static bool Identity(Lane[] v) => v.Select((x, i) => x == new Lane(v[0].Reg, i)).All(x => x);
        private Reg Materialize(Lane[] v)
        {
            if (Identity(v))
            {
                return v[0].Reg;
            }

            var tmp = Temp();
            Move(tmp, v);
            return tmp;
        }

        private Lane[] Binary(Alu op, Lane[] lhs, Lane[] rhs, Modifier modifier = Modifier.None)
        {
            int n = Math.Max(lhs.Length, rhs.Length);
            lhs = Expand(lhs, n);
            rhs = Expand(rhs, n);
            int pattern = rhs.All(x => x == rhs[0]) ? rhs[0].Component : 4;
            var b = pattern == 4 ? Materialize(rhs) : rhs[0].Reg;
            var dst = Temp();
            foreach (var a in lhs.Select(v => v.Reg).Distinct())
            {
                int mask = 0, swizzle = 0;
                for (int i = 0; i < n; i++)
                {
                    if (lhs[i].Reg == a)
                    {
                        swizzle |= lhs[i].Component << (3 * i);
                        mask |= 1 << i;
                    }
                }

                Arithmetic(dst, mask, op, a, swizzle, b, pattern, modifier);
            }
            return Vector(dst, n);
        }

        private Lane[] Sub(Lane[] a, Lane[] b) => Binary(Alu.Add, b, a, Modifier.Negate);
        private Lane[] Complex(ScalarOp op, Lane[] value)
        {
            var dst = Temp();
            for (int i = 0; i < value.Length; i++)
            {
                var src = value[i];
                int mask = 1 << i;
                Emit(() => Usse.Complex(op, Number(dst), mask, Physical(src.Reg), src.Component), dst, src.Reg);
            }
            return Vector(dst, value.Length);
        }

        private Lane[] Sample(int unit, Lane[] uv)
        {
            if (vertex || uv.Length != 2)
            {
                throw new InvalidDataException("GXM requires fragment sampler2D");
            }

            var coord = Materialize(uv);
            if (coord.Bank != Bank.Temp)
            {
                coord = Temp();
                Move(coord, uv);
            }
            var dst = Temp();
            Emit(() => Usse.Sample(Number(dst), Number(coord), samplerBase[unit]), dst, coord);
            Emit(() => Usse.SampleNop);
            return Vector(dst);
        }

        private void PackColor(Reg dst, Lane[] data)
        {
            if (data.Length != 4)
            {
                throw new InvalidDataException("Expected float4 color");
            }

            var src = Materialize(data);
            Emit(() => Usse.PackColor(Physical(dst), Physical(src)), dst, src);
        }
    }
}
