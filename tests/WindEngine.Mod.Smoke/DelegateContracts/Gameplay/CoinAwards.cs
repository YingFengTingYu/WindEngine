using MathNet.Numerics.Distributions;
using WindEngine.Mod;

public static class CoinAwards
{
#if NET11_0
    private const string Framework = "net11.0";
#else
    private const string Framework = "net10.0";
#endif

    [ModImport("bonus")]
    private static int Bonus() => throw new NotSupportedException();

    [ModCallback("score.award.v1")]
    public static int Award(int points)
    {
        if (!DiscreteUniform.IsValidParameterSet(0, points))
        {
            return 0;
        }

        var round = new RoundRewards(Bonus());
        var score = round.Settle(Convert.ToInt32(ModApi.Proceed()));
        Console.WriteLine("Delegate awards (" + Framework + "): " + score);
        return score;
    }

    private delegate void AwardRule(ref int score);

    private interface ISeasonReward
    {
        void Apply(ref int score);
    }

    private sealed class RoundRewards(int bonus) : ISeasonReward
    {
        private event AwardRule? Awarding;

        public void AddMedal(ref int score)
        {
#if REWARD_POOL
            int[] medals = [0, 2, 2, 5, 9], season = [1, 2, 7, 7], retired = [5, 7];
            var available = medals[1..^1].Union(season[..^1]).Except(retired);
            score += available.Sum();
#else
            score += 3;
#endif
        }
        void ISeasonReward.Apply(ref int score) => score += bonus;

#if AWARD_BINDER
        public void AddMedal(string medal) => throw new InvalidOperationException("A text medal cannot update a score.");
#endif
        public int Settle(int score)
        {
#if AWARD_BINDER
            var rule = new AwardRuleBinder();
            var award = GetType().GetMethod(nameof(AddMedal),
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance,
                rule, [typeof(int).MakeByRefType()], null);
            if (award == null || rule.Candidates != 2)
                throw new InvalidOperationException("Expected the two medal rules in the mod DLL.");
            var medal = award.CreateDelegate<AwardRule>(this);
#else
            var medal = (AwardRule)Delegate.CreateDelegate(typeof(AwardRule), this, nameof(AddMedal));
#endif
            var map = GetType().GetInterfaceMap(typeof(ISeasonReward));
            var season = map.TargetMethods[0].CreateDelegate<AwardRule>(this);

            Awarding += medal;
            Awarding += season;
            Awarding += medal;
            Awarding -= medal;

            var handlers = Awarding!.GetInvocationList();
            if (handlers.Length != 2 || !ReferenceEquals(handlers[0], medal) || !ReferenceEquals(handlers[1], season))
            {
                throw new InvalidOperationException("The award event lost a registered rule.");
            }

            object?[] arguments = [score];
            Awarding.DynamicInvoke(arguments);
            return (int)arguments[0]!;
        }
    }
}
