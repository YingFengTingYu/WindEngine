using System.Text.Json;
using WindEngine.App;
#if NETSTANDARD2_1
using WindEngine.Compatibility;
#endif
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
    public bool Music { get; set; }
}

/// <summary>Immutable event definitions and dependencies owned by the resource manager.</summary>
public sealed class AudioBank
{
    internal AudioEventCatalog Catalog { get; }
    internal ResourceManager Resources { get; }
    internal Dictionary<string, MusicTrack> Tracks { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int EventCount => Catalog.Events.Count;
    public int NodeCount => Catalog.Nodes.Count;

    internal AudioBank(ResourceLoadContext context, AudioEventCatalog catalog)
    {
        Resources = context.Resources;
        Catalog = catalog;
        var music = catalog.Nodes.Values.SelectMany(n => n.Clips).Select(c => c.Media).ToHashSet();
        foreach (var pair in catalog.Media)
        {
            // Score clips need the device sample rate. Keep the encoded bytes until the
            // selected segment is prepared. Short sounds use the shared decoded resource.
            if (music.Contains(pair.Key))
                catalog.Encoded.Add(pair.Key, context.Require<BinaryResource>(pair.Value).Bytes);
            else catalog.Clips.Add(pair.Key, context.Require<SoundClip>(pair.Value));
        }
        foreach (var pair in catalog.Tracks)
            Tracks.Add(pair.Key, context.Require<MusicTrack>(pair.Value));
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
    public string Type => "wind.audioBank";
    public int FormatVersion => 1;
    public AudioBank Load(ResourceLoadContext context, ResourcePayload payload) =>
        new(context, AudioBank.Read(payload.Bytes.Span));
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
