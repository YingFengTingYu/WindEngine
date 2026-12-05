namespace WindEngine;

// Slots follow the engine resource order. Loading takes place only after primary fonts miss.
internal sealed class FontFallbackChain(Func<int, StbFontFace> load)
{
    internal const int ColorSlot = 1;
    internal const int UpperSlot = 3;
    internal const int Count = UpperSlot + 1;
    private readonly StbFontFace[] loaded = new StbFontFace[Count];
    internal StbFontFace Get(int slot)
    {
        lock (loaded) return loaded[slot] ??= load(slot);
    }
}
