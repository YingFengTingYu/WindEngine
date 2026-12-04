using System;
using System.Collections.Generic;
using System.Numerics;
using AwardRow = (byte Flags, long Points, byte Bonus);

internal static class CoinAwardQueue
{
    private static LinkedList<AwardRow> pending;

    // Each loaded version gives the next three matching coins its own bonus.
#if NAMED_AWARD_QUEUE
    internal static void Reset(AwardRow rule)
    {
        var queue = typeof(LinkedList<AwardRow>);
        object[] args = { new[] { rule, rule, rule } };
        pending = (LinkedList<AwardRow>)queue.Assembly.CreateInstance(queue.FullName!, false,
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null, args, null, null)!;
    }
#else
    internal static void Reset(AwardRow rule) =>
        pending = (LinkedList<AwardRow>)Activator.CreateInstance(typeof(LinkedList<AwardRow>),
            new object[] { new[] { rule, rule, rule } })!;
#endif

    internal static int Collect(int points, int score)
    {
        var next = pending.First;
        if (next == null || next.Value.Points != points) return score;
        pending.Remove(next);
        return AddBonus(score, next.Value.Bonus);
    }

    private static T AddBonus<T>(T score, byte bonus) where T : INumber<T> =>
        checked(score + T.CreateChecked(bonus));
}
