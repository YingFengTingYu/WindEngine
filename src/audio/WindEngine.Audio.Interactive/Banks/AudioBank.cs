using System.Text.Json;
using WindEngine.App;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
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
                if (music.Contains(pair.Key)) score.Add(pair.Key, Resources.Get<BinaryResource>(id));
                else sounds.Add(pair.Key, Resources.Get<SoundClip>(id));
            }
            else if (music.Contains(pair.Key))
                catalog.Encoded.Add(pair.Key, context.Require<BinaryResource>(pair.Value).Bytes);
            else catalog.Clips.Add(pair.Key, context.Require<SoundClip>(pair.Value));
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

    internal Pcm16SoundBuffer? ReadDeferred(string media, AudioFormat? format = null)
    {
        if (sounds.TryGetValue(media, out var sound))
        {
            if (Cache.Find(this, sound.Entry, 0) is { } cached) return cached;
            using var lease = sound.Load();
            return Cache.Add(this, sound.Entry, 0, lease.Value.Buffer);
        }
        if (!score.TryGetValue(media, out var binary)) return null;
        int rate = format?.SampleRate ?? 0;
        if (Cache.Find(this, binary.Entry, rate) is { } buffer) return buffer;
        using var bytes = binary.Load();
        var pcm = PreparedAudioDecoder.Decode(bytes.Value.Bytes, format)
            ?? throw new InvalidDataException($"Invalid score clip '{media}'.");
        return Cache.Add(this, binary.Entry, rate, pcm);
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
            if (Cache.Find(this, binary.Entry, format.SampleRate) != null) return;
            using var lease = await binary.LoadAsync(priority, token);
            token.ThrowIfCancellationRequested();
            ReadDeferred(media, format);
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
