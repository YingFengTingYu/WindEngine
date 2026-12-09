using WindEngine.Mod;

namespace Hello.Mod
{
    public sealed class ScoreRules(int bonus)
    {
        public int Bonus { get; } = bonus;
        public int OriginalCalls { get; private set; }
        public static int OriginalNotifications { get; private set; }

        [ModExport("bonus")]
        public int GetBonus() => Bonus;

        [ModExport("round")]
        public static string GetRound() => "final";

        [ModHook("score.award.v1")]
        public int Award(int points)
        {
            try
            {
                ArgumentOutOfRangeException.ThrowIfNegative(points);
                return points + 1;
            }
            finally { OriginalCalls++; }
        }

        [ModHook("score.label")]
        public static string? Label(string? value) => value;

        [ModHook("score.enabled")]
        public static bool Enabled(bool value) => value;

        [ModHook("score.notify")]
        public static void Notify() => OriginalNotifications++;

        [ModHook("score.scale")]
        public static uint Scale(uint value, float factor, double add) => checked((uint)(value * (double)factor + add));

        [ModHook("score.count")]
        public static int Count() => 0;
    }
}
