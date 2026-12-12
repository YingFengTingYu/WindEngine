namespace WindEngine.Fonts;

// Slots follow the engine resource order. Loading takes place only after primary fonts miss.
internal sealed class FontFallbackChain
{
    internal const int ColorSlot = 1;
    internal const int UpperSlot = 3;
    internal const int Count = UpperSlot + 1;
    private readonly FontFace[] loaded = new FontFace[Count];
    private readonly Func<int, FontFace> load;
    internal FontFallbackChain Measurement { get; }
    internal bool HasVerticalMeasurement { get; }

    internal FontFallbackChain(Func<int, FontFace> load, Func<int, FontFace> loadMetrics = null, bool hasVerticalMeasurement = false)
    {
        this.load = load;
        HasVerticalMeasurement = hasVerticalMeasurement;
        if (loadMetrics != null) Measurement = new(slot =>
        {
            lock (loaded) if (loaded[slot] is { IsDisposed: false } face) return face;
            return loadMetrics(slot) ?? Get(slot);
        });
    }

    internal FontFace Get(int slot)
    {
        lock (loaded) if (loaded[slot] is { IsDisposed: false } face) return face;
        // Load outside the slot lock. The loader can re-enter the shared face store.
        var candidate = load(slot);
        lock (loaded) return loaded[slot] is { IsDisposed: false } existing ? existing : loaded[slot] = candidate;
    }
}
