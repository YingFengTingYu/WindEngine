using System;
using WindEngine.Mod;

public static class RejectedCoinAwards
{
    [ModEntry]
    public static void Initialize()
    {
        CoinAwardRules.Initialize();
        throw new InvalidOperationException("Rejected after initializing coin awards.");
    }
}
