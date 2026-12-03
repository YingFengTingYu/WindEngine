using WindEngine.Mod;

namespace Unsupported
{
    public static class Awards
    {
        [ModCallback("score.award.v1")]
        public static int Award(int points) => Environment.ProcessorCount;
    }
}
