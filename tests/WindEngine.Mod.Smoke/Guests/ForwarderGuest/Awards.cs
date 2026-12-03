using ForwardedRules;
using WindEngine.Mod;

namespace ForwarderGuest
{
    public static class Awards
    {
        [ModCallback("score.award.v1")]
        public static int Award(int points)
        {
            Catalog.Nested nested = Catalog.Make(points);
            return Catalog.Identity() == typeof(Box<int>) ? nested.Open().Value + Box<int>.Uses : -1;
        }
    }
}
