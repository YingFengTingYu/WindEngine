using WindEngine.Mod;

public static class FailedEntry
{
    [ModEntry]
    public static void Initialize() => throw new InvalidOperationException("Loopback replacement failed in ModEntry.");
}
