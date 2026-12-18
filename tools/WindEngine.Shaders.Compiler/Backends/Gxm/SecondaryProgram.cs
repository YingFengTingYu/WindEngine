namespace WindEngine.Shaders.Compiler.Gxm
{
    public sealed partial class GxpCompiler
    {
        // Only new, immutable arithmetic results can enter this set. Phi copies,
        // branch predicates, stores and texture samples always use primary temps.
        private readonly HashSet<Reg> uniformTemps = [];
        private int[] secondarySlots = [];
        private int secondaryScratch;
        private bool writingSecondary;

        private bool Uniform(Lane lane) => lane.Reg.Bank == Bank.Secondary || uniformTemps.Contains(lane.Reg);

        private Reg Result(Lane[] left, Lane[]? right = null, Lane[]? third = null)
        {
            var result = Temp();
            if (left.All(Uniform) && (right == null || right.All(Uniform)) && (third == null || third.All(Uniform)))
            {
                uniformTemps.Add(result);
            }

            return result;
        }

        private ulong[] BuildSecondaryProgram(int reserved)
        {
            if (uniformTemps.Count == 0 || reserved >= 128)
            {
                return [];
            }

            // Reserve immutable inputs (uniforms, sampler state, literals) first.
            // A result consumed by the primary program must survive the entire
            // secondary program, even if its primary use was earlier in source order.
            var intervals = new LiveIntervals(nextTemp);
            for (int pc = 0; pc < words.Count; pc++)
            {
                Word word = words[pc];
                for (int i = 0; i < word.Registers.Length; i++)
                {
                    Reg reg = word.Registers[i];
                    if (uniformTemps.Contains(reg))
                    {
                        intervals.Touch(reg.Index, word.Secondary ? pc : words.Count, afterReads: word.Secondary && i == 0);
                    }
                }
            }

            // If the additional SA space is unavailable, keep all instructions
            // in their original order and use the normal primary TEMP allocator.
            if (!intervals.TryAllocate((128 - reserved) / 4, out var slots, out int vectors, out _))
            {
                return [];
            }

            secondarySlots = slots;
            foreach (Reg reg in uniformTemps)
            {
                slots[reg.Index] = reserved + slots[reg.Index] * 4;
            }

            secondaryScratch = vectors * 4;

            writingSecondary = true;
            var instructions = words.Where(word => word.Secondary).Select(word => word.Encode()).ToList();
            writingSecondary = false;
            instructions.Add(Usse.SecondaryEnd);
            return instructions.ToArray();
        }
    }
}
