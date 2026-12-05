namespace WindEngine;

// Slots follow the engine resource order. Loading takes place only after primary fonts miss.
internal sealed class FontFallbackChain(Func<int, StbFontFace> load)
{
    internal const int ColorSlot = 3;
    internal const int Count = 7;
    private readonly StbFontFace[] loaded = new StbFontFace[Count];
    internal StbFontFace Get(int slot)
    {
        lock (loaded) return loaded[slot] ??= load(slot);
    }

    internal static int Preferred(int scalar) => scalar switch
    {
        >= 0x0590 and <= 0x05ff => 5,
        >= 0x0600 and <= 0x08ff or >= 0xfb50 and <= 0xfdff or >= 0xfe70 and <= 0xfeff => 4,
        >= 0x0900 and <= 0x097f or >= 0xa8e0 and <= 0xa8ff => 6,
        _ => 0
    };
}
