using WindEngine.Audio.Decoding;
using WindEngine.Resources;

namespace WindEngine.Audio.Interactive;

// Owned by the loader and accessed on the resource thread only. Prepared voices keep
// immutable buffers alive independently of the LRU, even after an eviction.
internal sealed class AudioPcmCache
{
    private readonly record struct Key(ResourceEntry Entry, int Rate, long Page);
    private sealed record Item(Key Key, Pcm16SoundBuffer Buffer)
    {
        internal readonly HashSet<AudioBank> Users = [];
        internal long Size => Buffer.Samples.Length * (long)sizeof(short);
    }
    private readonly LinkedList<Item> order = new();
    private readonly Dictionary<Key, LinkedListNode<Item>> entries = [];
    private long budget = 32L << 20;
    internal long Bytes { get; private set; }
    internal long Hits { get; private set; }
    internal long Budget
    {
        get => budget;
        set
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            budget = value;
            Trim();
        }
    }

    internal Pcm16SoundBuffer? Find(AudioBank user, ResourceEntry entry, int rate, long page = 0)
    {
        if (!entries.TryGetValue(new(entry, rate, page), out var node)) return null;
        node.Value.Users.Add(user);
        order.Remove(node);
        order.AddFirst(node);
        Hits++;
        return node.Value.Buffer;
    }

    internal Pcm16SoundBuffer Add(AudioBank user, ResourceEntry entry, int rate, Pcm16SoundBuffer buffer, long page = 0)
    {
        var item = new Item(new(entry, rate, page), buffer);
        if (item.Size > budget) return buffer;
        if (entries.TryGetValue(item.Key, out var present))
        {
            present.Value.Users.Add(user);
            return present.Value.Buffer;
        }
        item.Users.Add(user);
        entries.Add(item.Key, order.AddFirst(item));
        Bytes += item.Size;
        Trim();
        return buffer;
    }

    internal void Release(AudioBank user)
    {
        for (var n = order.First; n != null;)
        {
            var next = n.Next;
            if (n.Value.Users.Remove(user) && n.Value.Users.Count == 0) Remove(n);
            n = next;
        }
    }

    private void Trim()
    {
        while (Bytes > budget) Remove(order.Last!);
    }

    private void Remove(LinkedListNode<Item> node)
    {
        order.Remove(node);
        entries.Remove(node.Value.Key);
        Bytes -= node.Value.Size;
    }
}
