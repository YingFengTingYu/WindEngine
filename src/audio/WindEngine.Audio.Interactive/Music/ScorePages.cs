using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.IO;
using WindEngine.Resources;

namespace WindEngine.Audio.Interactive;

internal sealed class ScoreSource(Func<Stream>? open, ResourceRef<BinaryResource>? owner = null)
{
    internal readonly Func<Stream>? Open = open;
    internal readonly ResourceRef<BinaryResource>? Owner = owner;
    internal readonly List<(double EntryMs, MusicClip Clip)> Entries = [];
    internal volatile (long Index, WeakReference<Pcm16SoundBuffer> Buffer)[] Primed = [];

    // A late switch can join after the pickup has already begun. Prime the
    // actual entry and its first page crossing, without scanning whole stems.
    internal long[] PreparationPages(int rate)
    {
        const int maxPages = 5; // File head plus up to two distinct entry windows.
        const int size = ScorePages.Size;
        var indices = new SortedSet<long> { 0 };
        foreach (var (entryMs, clip) in Entries)
        {
            if (indices.Count >= maxPages) break;
            if (clip.EntryWindow(entryMs, rate) is not { } window) continue;
            long first = window.Source / size;
            indices.Add(first);
            long toNext = size - window.Source % size;
            if (indices.Count < maxPages && toNext < size && toNext < window.Count && window.Source + toNext < window.Period)
                indices.Add(first + 1);
        }
        return indices.ToArray();
    }

    internal Pcm16SoundBuffer? Prepared(long page, int rate)
    {
        foreach (var (index, buffer) in Primed)
            if (index == page && buffer.TryGetTarget(out var pcm) && pcm.Format.SampleRate == rate) return pcm;
        return null;
    }
}

// One producer per output. The device lock serializes changes to the desired
// window. Workers only see immutable batches and publish fully decoded pages.
// Replacing a batch drops superseded work even when storage is slow.
internal sealed class ScorePages(AudioEventCatalog catalog, AudioFormat format, Func<string, Stream> open, string directory)
{
    internal const int Size = ScoreDecoder.PageFrames;
    internal const int MaxPages = 512; // 16 MiB of stereo PCM16 across the entire output.
    internal const int MaxHeads = 24;
    private int heads;
    private readonly record struct Key(string Media, long Index);

    private sealed class Input(string media, ScoreSource? source)
    {
        internal readonly string Media = media;
        internal readonly ScoreSource? Source = source;
        internal ReadOnlyMemory<byte> Detached;
        internal volatile bool Loaded;
        internal volatile bool Retired;
        internal volatile Exception? Error;
        internal bool NeedsOwner => Source?.Owner != null && !Loaded && Error == null;
    }

    private sealed class Page(Input input, long start)
    {
        internal readonly Input Input = input;
        internal readonly long Start = start;
        internal long Due;
        internal volatile Pcm16SoundBuffer? Pcm;
        internal volatile Exception? Error;
    }

    private Dictionary<Key, Page> current = [], wanted = [];
    private Dictionary<string, Input> inputs = [], nextInputs = [];
    private volatile Page[] batch = [];
    private Exception? budgetError;
    private int running;
    private readonly Dictionary<Input, ScoreDecoder> cursors = [];
    private readonly HashSet<Input> playing = [];
    private float[]? scratch;

    internal int AllocatedBytes => batch.Length * Size * 2 * sizeof(short);
    internal bool OverBudget { get; private set; }
    internal bool Ready => Array.TrueForAll(batch, static p => p.Pcm != null || p.Error != null);
    internal bool Primed
    {
        get
        {
            foreach (var page in batch)
            {
                if (page.Due < Size / 2 && page.Pcm == null && page.Error == null) return false;
            }
            return true;
        }
    }

    internal Exception? Failure
    {
        get
        {
            foreach (var page in batch)
                if (page.Due != long.MaxValue && page.Error is { } error) return error;
            return budgetError;
        }
    }

    // Only spend spare capacity on immediate triggers. Never let speculative
    // pages delay playback, cause a preparation failure or evict a playing page.
    internal void RequestHead(string media, long source, long period, long count)
    {
        if (heads >= MaxHeads || wanted.Count > MaxPages - 3 || catalog.Bank?.Score(media)?.Owner != null) return;
        long first = Math.Min(period - source, Size - source % Size);
        // Cover the first handoff, even when a trim lands at the end of a page.
        Request(media, source, period, Math.Min(count, first + Size), long.MaxValue);
        heads++;
    }

    // Request at most one traversal of a repeating source. A negative trim
    // wraps into the previous period, as in the sample mixer.
    internal void Request(string media, long source, long period, long frames, long due)
    {
        if (OverBudget) return;
        if (!nextInputs.TryGetValue(media, out var input))
        {
            if (!inputs.TryGetValue(media, out input)) input = new(media, catalog.Bank?.Score(media));
            nextInputs.Add(media, input);
        }
        frames = Math.Min(period, frames);
        while (frames > 0)
        {
            var key = new Key(media, source / Size);
            if (!wanted.TryGetValue(key, out var page))
            {
                if (wanted.Count == MaxPages)
                {
                    OverBudget = true;
                    return;
                }
                if (!current.TryGetValue(key, out page))
                {
                    page = new(input, key.Index * Size);
                    page.Pcm = input.Source?.Prepared(key.Index, format.SampleRate);
                }
                page.Due = due;
                wanted.Add(key, page);
            }
            else page.Due = Math.Min(page.Due, due);
            long n = Math.Min(period - source, Size - source % Size);
            source += n;
            if (source == period) source = 0;
            frames -= n;
            if (frames > 0 && due != long.MaxValue) due += n;
        }
    }

    internal Pcm16SoundBuffer? Find(string media, long source) =>
        current.GetValueOrDefault(new(media, source / Size))?.Pcm;

    internal void ResetRequests()
    {
        wanted.Clear();
        nextInputs.Clear();
        OverBudget = false;
        heads = 0;
    }

    internal void Commit()
    {
        budgetError = OverBudget ? new InvalidDataException($"More than {MaxPages} simultaneous music pages.") : null;
        if (OverBudget) ResetRequests();
        bool changed = current.Count != wanted.Count;
        if (!changed)
            foreach (var key in wanted.Keys)
                if (!current.ContainsKey(key)) { changed = true; break; }
        if (changed)
            foreach (var pair in inputs)
                if (!nextInputs.ContainsKey(pair.Key)) pair.Value.Retired = true;
        (current, wanted) = (wanted, current);
        (inputs, nextInputs) = (nextInputs, inputs);
        ResetRequests();
        if (!changed) return;
        var pages = current.Values.ToArray();
        Array.Sort(pages, static (a, b) => a.Due.CompareTo(b.Due));
        batch = pages;
        Wake();
    }

    // Packages that forbid worker access must be acquired on the resource
    // thread. Copy one selected input per update, outside the device lock.
    internal void PumpOwner()
    {
        foreach (var page in batch)
        {
            var input = page.Input;
            if (!input.NeedsOwner || page.Pcm != null || input.Retired) continue;
            try
            {
                var binary = input.Source!.Owner!;
                using var lease = binary.Load();
                input.Detached = AudioBank.Snapshot(binary.Entry, lease.Value.Bytes);
                input.Loaded = true;
            }
            catch (Exception error) { input.Error = error; }
            Wake();
            break;
        }
    }

    private void Wake()
    {
        if (Interlocked.CompareExchange(ref running, 1, 0) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(static state => ((ScorePages)state!).Run(), this);
    }

    private Stream Open(Input input)
    {
        if (input.Loaded) return new ReadOnlyMemoryStream(input.Detached);
        if (input.Source?.Open is { } acquire) return acquire();
        if (catalog.Encoded.TryGetValue(input.Media, out var data)) return new ReadOnlyMemoryStream(data);
        return open(directory + catalog.Media[input.Media]);
    }

    private void Run()
    {
        Page[] snapshot = batch;
        try
        {
            foreach (var input in cursors.Keys.ToArray())
                if (input.Retired) Close(input);
            foreach (var page in snapshot)
                if (Volatile.Read(ref page.Due) != long.MaxValue) playing.Add(page.Input);
            foreach (var page in snapshot)
            {
                if (!ReferenceEquals(snapshot, batch)) return;
                var input = page.Input;
                if (input.Retired || page.Pcm != null || page.Error != null || input.NeedsOwner) continue;
                try
                {
                    if (input.Error != null) { page.Error = input.Error; continue; }
                    if (!cursors.TryGetValue(input, out var cursor))
                    {
                        var stream = Open(input);
                        if (input.Retired) { stream.Dispose(); return; }
                        cursor = new ScoreDecoder(stream, format);
                        cursors.Add(input, cursor);
                    }
                    if (!ReferenceEquals(snapshot, batch)) return;
                    page.Pcm = cursor.Read(page.Start, scratch ??= new float[Size * 2]);
                }
                catch (Exception error)
                {
                    input.Error = page.Error = new InvalidDataException($"Cannot decode score clip '{input.Media}'.", error);
                }
            }
            // An untriggered phrase keeps its head pages, not open files,
            // decompressed bundle data or a Vorbis decoder per alternative.
            foreach (var input in cursors.Keys.ToArray())
                if (!playing.Contains(input)) Close(input);
            if (snapshot.Length == 0) scratch = null;
        }
        finally
        {
            playing.Clear();
            Volatile.Write(ref running, 0);
            // An owner read or a new plan can arrive just before the worker retires.
            if (!ReferenceEquals(snapshot, batch) ||
                Array.Exists(snapshot, static p => !p.Input.Retired && p.Pcm == null && p.Error == null && !p.Input.NeedsOwner))
                Wake();
        }
    }

    private void Close(Input input)
    {
        cursors.Remove(input, out var old);
        try { old!.Dispose(); }
        catch (Exception error) { Debug.Log(DebugType.Error, $"Cannot close score clip '{input.Media}': {error.Message}"); }
    }
}
