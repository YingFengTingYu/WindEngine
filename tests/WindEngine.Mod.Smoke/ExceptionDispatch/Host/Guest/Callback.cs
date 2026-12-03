using WindEngine.Mod;

public static class WaveCallback
{
    [ModCallback("wave.update")]
    public static void Update()
    {
#line 210 "WaveCallback.cs"
        TraceCases.Escape();
#line default
    }

    [ModCallback("wave.budget")]
    public static int Budget(bool spend)
    {
        try
        {
            if (spend)
            {
                TraceCases.SpendBudget();
            }
        }
        catch (Exception)
        {
            return -1;
        }

        return 42;
    }
}
