using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using WindEngine.Mod;

namespace LinkedScores;

public static class ExtraScore
{
    public static int Value;

    public static int Adjust(int points) => Value + RewardRules.Bonus(points);

    [ModuleInitializer]
    internal static void Initialize() => Value += 20;

    [ModEntry]
    public static void Start()
    {
        if (Adjust(0) != 20 || !ReferenceEquals(Assembly.GetExecutingAssembly(), typeof(ExtraScore).Assembly))
        {
            throw new InvalidOperationException("Linked initializer or executing assembly identity.");
        }
        Value++;
    }

    [ModCallback("linked.bonus")]
    public static int AddBonus(int points) => (int)ModApi.Proceed()! + Adjust(points);

    public sealed class Tier;
}

public static class SharedCounter<T>
{
    public static int Value;
    public static U Echo<U>(U value) => value;
}

internal sealed class SecretScores;
