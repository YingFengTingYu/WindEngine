namespace WindEngine;

// Slots follow the engine resource order. Loading takes place only after primary fonts miss.
internal sealed class FontFallbackChain
{
    internal const int ColorSlot = 1;
    internal const int UpperSlot = 3;
    internal const int Count = UpperSlot + 1;
    private readonly StbFontFace[] loaded = new StbFontFace[Count];
    private readonly Func<int, StbFontFace> load;
    internal FontFallbackChain Measurement { get; }
    internal bool HasVerticalMeasurement { get; }

    internal FontFallbackChain(Func<int, StbFontFace> load, Func<int, StbFontFace> loadMetrics = null, bool hasVerticalMeasurement = false)
    {
        this.load = load;
        HasVerticalMeasurement = hasVerticalMeasurement;
        if (loadMetrics != null) Measurement = new(slot =>
        {
            lock (loaded) return loaded[slot] ?? loadMetrics(slot) ?? Get(slot);
        });
    }

    internal StbFontFace Get(int slot)
    {
        lock (loaded) return loaded[slot] ??= load(slot);
    }
}
