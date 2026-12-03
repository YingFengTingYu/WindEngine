using MathNet.Numerics.Distributions;
using WindEngine.Mod;

namespace CSharpAwards
{
    public static class Awards
    {
        private static int extra;

        [ModEntry]
        public static void Load() => extra = 2;

        [ModImport("bonus")]
        private static int Bonus() => throw new NotSupportedException();

        [ModCallback("score.award.v1")]
        public static int Award(int points)
        {
            if (!DiscreteUniform.IsValidParameterSet(0, points))
            {
                return 0;
            }

            return Convert.ToInt32(ModApi.Proceed()) + 1 + extra + Bonus();
        }
    }
}
