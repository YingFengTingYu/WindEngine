namespace WindEngine.Audio.Interactive;

internal static class AudioEventNames
{
    internal static uint Resolve(IReadOnlyDictionary<string, uint> aliases, string name) =>
        aliases.TryGetValue(name, out uint id) ? id : Hash(name);

    internal static uint Hash(string name)
    {
        BclCompat.ThrowIfNull(name);
        uint result = 2166136261;
        foreach (byte value in System.Text.Encoding.UTF8.GetBytes(name.ToLowerInvariant()))
            result = unchecked(result * 16777619) ^ value;
        return result;
    }
}
