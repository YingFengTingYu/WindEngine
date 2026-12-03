using ImmutableRules;
using WindEngine.Mod;

namespace LibraryProfileGuest
{
    public static class Awards
    {
        [ModCallback("score.award.v1")]
        public static int Award(int input) => Scores.FromStack(input);
    }
}
