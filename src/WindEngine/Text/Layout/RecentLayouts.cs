#if ILBACKPORT
// The phone converter cannot lower nullable attributes on generic constraints.
#nullable disable annotations
#endif
namespace WindEngine.Text.Layout;

// A measure pass and a paint pass often alternate between two constraints.
// Each publication pairs its key and value, even with concurrent readers.
internal struct RecentLayouts<TKey, TLayout> where TKey : struct, IEquatable<TKey> where TLayout : class
{
    private sealed record Entry(TKey Key, TLayout Layout);
    private volatile Entry first;
    private volatile Entry second;

    internal TLayout Find(in TKey key)
    {
        if (first is { } a && a.Key.Equals(key)) return a.Layout;
        if (second is { } b && b.Key.Equals(key)) return b.Layout;
        return null;
    }

    internal void Store(in TKey key, TLayout layout)
    {
        second = first;
        first = new(key, layout);
    }

    internal void Clear()
    {
        first = null;
        second = null;
    }
}
