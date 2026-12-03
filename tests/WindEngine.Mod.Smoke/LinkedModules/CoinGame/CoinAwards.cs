using WindEngine.Mod;

public static class CoinAwards
{
    [ModEntry]
    public static void Initialize() => CoinAwardRules.Initialize();
}
