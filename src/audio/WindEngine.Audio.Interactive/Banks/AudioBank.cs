using System.Text.Json;
using WindEngine.Assets;
using WindEngine.App;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using WindEngine.IO;
using WindEngine.Resources;
using WindEngine.Resources.Loading;

namespace WindEngine.Audio.Interactive;

internal sealed record AudioEventPolicy
{
    public int Priority { get; set; }
    public int MaxInstances { get; set; }
    public int MaxPerObject { get; set; }
    public uint CooldownMs { get; set; }
    public string Overflow { get; set; } = "reject";
    public uint DuckBus { get; set; }
    public double DuckDb { get; set; }
    public uint DuckAttackMs { get; set; }
    public uint DuckReleaseMs { get; set; }
    public bool Music { get; set; }
    public uint Bus { get; set; }
}

/// <summary>Immutable event definitions and dependencies owned by the resource manager.</summary>
public sealed class AudioBank
{
    internal AudioEventCatalog Catalog { get; }
    internal ResourceManager Resources { get; }
    internal Dictionary<string, MusicTrack> Tracks { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, ResourceRef<MusicTrack>> DeferredTracks { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, ResourceRef<AudioStream>> Streams { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ResourceRef<SoundClip>> sounds = [];
    private readonly Dictionary<string, ResourceRef<BinaryResource>> score = [];
    private readonly Dictionary<string, ScoreSource> sources = [];
    internal bool HasOwnerScores { get; }
    internal AudioPcmCache Cache { get; }
    public int EventCount => Catalog.Events.Count;
    public int NodeCount => Catalog.Nodes.Count;

    internal AudioBank(ResourceLoadContext context, AudioEventCatalog catalog, AudioPcmCache cache)
    {
        Resources = context.Resources;
        Catalog = catalog;
        catalog.Bank = this;
        Cache = cache;
        var music = catalog.Nodes.Values.SelectMany(n => n.Clips).Select(c => c.Media).ToHashSet();
        foreach (var pair in catalog.Media)
        {
            // Score clips need the device sample rate. Keep the encoded bytes until the
            // selected segment is prepared. Short sounds use the shared decoded resource.
            if (catalog.Deferred(pair.Value))
            {
                var id = context.Resolve(pair.Value);
                if (music.Contains(pair.Key))
                {
                    var binary = Resources.Get<BinaryResource>(id);
                    score.Add(pair.Key, binary);
                    var entry = binary.Entry;
                    sources.Add(pair.Key, entry.Package is AssetPackage { WorkerSafe: true } assets
                        ? new ScoreSource(assets.PrepareStream(entry.Descriptor)) : new ScoreSource(null, binary));
                    if (sources[pair.Key].Owner != null) HasOwnerScores = true;
                }
                else sounds.Add(pair.Key, Resources.Get<SoundClip>(id));
            }
            else if (music.Contains(pair.Key))
            {
                var bytes = context.Require<BinaryResource>(pair.Value).Bytes;
                var entry = Resources.Get<BinaryResource>(context.Resolve(pair.Value)).Entry;
                catalog.Encoded.Add(pair.Key, Snapshot(entry, bytes));
            }
            else catalog.Clips.Add(pair.Key, context.Require<SoundClip>(pair.Value));
        }
        foreach (var segment in catalog.Nodes.Values)
        {
            if (segment.Kind != "musicSegment") continue;
            foreach (uint track in segment.Children)
            foreach (var clip in catalog.Nodes[track].Clips)
                if (sources.TryGetValue(clip.Media, out var source)) source.Entries.Add((segment.EntryMs, clip));
        }
        foreach (var pair in catalog.Tracks)
        {
            if (catalog.Loading.GetValueOrDefault(pair.Value) == "streaming")
                Streams.Add(pair.Key, Resources.Get<AudioStream>(context.Resolve(pair.Value)));
            else if (catalog.Deferred(pair.Value))
                DeferredTracks.Add(pair.Key, Resources.Get<MusicTrack>(context.Resolve(pair.Value)));
            else Tracks.Add(pair.Key, context.Require<MusicTrack>(pair.Value));
        }
    }

    internal ScoreSource? Score(string media) => sources.GetValueOrDefault(media);

    internal static ReadOnlyMemory<byte> Snapshot(ResourceEntry entry, ReadOnlyMemory<byte> bytes)
    {
        var payload = (entry.SharedSource ?? entry).Payload;
        return payload != null && payload.Bytes.Equals(bytes) ? payload.Snapshot() : bytes.ToArray();
    }

    // Only the sound graph consumes complete buffers, including shared score/sound media.
    internal Pcm16SoundBuffer? ReadDeferred(string media)
    {
        if (sounds.TryGetValue(media, out var sound))
        {
            if (Cache.Find(this, sound.Entry, 0) is { } cached) return cached;
            using var lease = sound.Load();
            return Cache.Add(this, sound.Entry, 0, lease.Value.Buffer);
        }
        if (!score.TryGetValue(media, out var binary)) return null;
        if (Cache.Find(this, binary.Entry, 0) is { } buffer) return buffer;
        using var bytes = binary.Load();
        var pcm = PreparedAudioDecoder.Decode(bytes.Value.Bytes)
            ?? throw new InvalidDataException($"Invalid score clip '{media}'.");
        return Cache.Add(this, binary.Entry, 0, pcm);
    }

    internal async Task PrepareAsync(string media, AudioFormat format, ResourceLoadPriority priority, CancellationToken token)
    {
        // Named music layers and compact catalogs can use an internal key distinct from the asset ID.
        if (!Catalog.Media.ContainsKey(media))
            media = Catalog.Media.FirstOrDefault(entry => entry.Value == media).Key ?? throw new KeyNotFoundException(media);
        if (sounds.TryGetValue(media, out var sound))
        {
            if (Cache.Find(this, sound.Entry, 0) != null) return;
            using var lease = await sound.LoadAsync(priority, token);
            token.ThrowIfCancellationRequested();
            Cache.Add(this, sound.Entry, 0, lease.Value.Buffer);
        }
        else if (score.TryGetValue(media, out var binary))
        {
            var source = sources[media];
            var entry = binary.Entry;
            var indices = source.PreparationPages(format.SampleRate);
            var pages = Array.ConvertAll(indices, i => Cache.Find(this, entry, format.SampleRate, i));
            if (Array.Exists(pages, static page => page == null))
            {
                Func<Stream>? open = source.Open;
                if (open == null)
                {
                    using var lease = await binary.LoadAsync(priority, token);
                    token.ThrowIfCancellationRequested();
                    // An owner-only payload may be pooled. Detach before leaving the owner.
                    var bytes = Snapshot(entry, lease.Value.Bytes);
                    open = () => new ReadOnlyMemoryStream(bytes);
                }
                await Task.Run(() =>
                {
                    using var decoder = new ScoreDecoder(open(), format);
                    var scratch = new float[ScoreDecoder.PageFrames * 2];
                    for (int i = 0; i < indices.Length; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        pages[i] ??= decoder.Read(indices[i] * ScoreDecoder.PageFrames, scratch);
                    }
                }, token);
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < indices.Length; i++)
                    pages[i] = Cache.Add(this, entry, format.SampleRate, pages[i]!, indices[i]);
            }
            var primed = new (long, WeakReference<Pcm16SoundBuffer>)[indices.Length];
            for (int i = 0; i < indices.Length; i++) primed[i] = (indices[i], new(pages[i]!));
            source.Primed = primed;
        }
    }

    internal static AudioEventCatalog Read(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var catalog = JsonSerializer.Deserialize(bytes, AudioEventJsonContext.Default.AudioEventCatalog)
                ?? throw new InvalidDataException("Missing audio bank.");
            catalog.Validate();
            return catalog;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException)
        {
            throw new InvalidDataException("Malformed audio bank.", error);
        }
    }
}

public sealed class AudioBankLoader : IResourceLoader<AudioBank>
{
    private readonly AudioPcmCache cache = new();
    public long PcmCacheBudgetBytes { get => cache.Budget; set => cache.Budget = value; }
    public long CachedPcmBytes => cache.Bytes;
    public long CacheHits => cache.Hits;
    public string Type => "wind.audioBank";
    public int FormatVersion => 1;
    public AudioBank Load(ResourceLoadContext context, ResourcePayload payload) =>
        new(context, AudioBank.Read(payload.Bytes.Span), cache);
    public void Unload(AudioBank asset) => cache.Release(asset);
}

public static class InteractiveAudioExtensions
{
    public static AudioEventPlayer LoadBank(this AudioService service, ResourceRef<AudioBank> bank, int? randomSeed = null)
    {
        BclCompat.ThrowIfNull(service);
        BclCompat.ThrowIfNull(bank);
        return AudioEventPlayer.Attach(service, bank.Load(), randomSeed);
    }

    public static Task<AudioEventPlayer> LoadBankAsync(this AudioService service, ResourceRef<AudioBank> bank,
        ResourceLoadPriority priority = ResourceLoadPriority.Normal, CancellationToken cancellation = default, int? randomSeed = null)
    {
        BclCompat.ThrowIfNull(service);
        BclCompat.ThrowIfNull(bank);
        bank.Manager.CheckThread();
        var loop = bank.Manager.OwnerLoop ?? AppLoop.Current;
        if (loop == null) return LoadOnOwner();
        // A game can initiate loading from the owner thread between frame callbacks.
        // Capture the right application context before awaiting the resource lease.
        using var scope = loop.Enter();
        return LoadOnOwner().WaitAsync(loop.Lifetime);

        async Task<AudioEventPlayer> LoadOnOwner()
        {
            var lease = await bank.LoadAsync(priority, cancellation);
            if (cancellation.IsCancellationRequested)
            {
                lease.Dispose();
                cancellation.ThrowIfCancellationRequested();
            }
            return AudioEventPlayer.Attach(service, lease, randomSeed);
        }
    }
}
