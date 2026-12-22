using WindEngine.Audio.Decoding;
using WindEngine.Resources;

namespace WindEngine.Audio.Interactive;

/// <summary>A seekable compressed music resource. A player owns its cursor and its lease.</summary>
public sealed class AudioStream
{
    private readonly ResourcePayload payload;
    private readonly string extension;
    internal AudioStream(ResourcePayload payload, string extension)
    {
        this.payload = payload;
        this.extension = extension;
    }
    internal StreamingMusicPlayback Open(int rate) => extension switch
    {
        ".ogg" => new VorbisMusicPlayback(payload.OpenRead(), static () => 1, rate),
        ".mp3" => new Mp3MusicPlayback(payload.OpenRead(), static () => 1, rate),
        _ => throw new InvalidDataException($"Unknown stream format '{extension}'.")
    };
}

public sealed class AudioStreamLoader : IResourceLoader<AudioStream>
{
    public string Type => "wind.audioStream";
    public int FormatVersion => 1;
    public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Streamed;
    public AudioStream Load(ResourceLoadContext context, ResourcePayload payload) =>
        new(payload, (context.Descriptor.Properties.GetValueOrDefault("extension") ??
            Path.GetExtension(context.Descriptor.Path)).ToLowerInvariant());
}

// Single producer on the application thread, single consumer on the device.
// Transport commands execute on the owner under the device lock. Disk access,
// seeking and decoder work are deferred to Fill, outside that lock.
internal sealed class BufferedMusic : Decoding.MusicPlayback
{
    private const int Block = 1024, Capacity = Block * 16;
    private readonly float[] ring = new float[Capacity * 2], scratch = new float[Block * 2];
    private readonly StreamingMusicPlayback decoder;
    private readonly double duration;
    private long read, written, underruns;
    private double origin;
    private bool seek;
    private volatile bool ended;
    internal long Underruns => Interlocked.Read(ref underruns);
    internal int AllocatedBytes => (ring.Length + scratch.Length) * sizeof(float);

    internal BufferedMusic(AudioStream stream, AudioService service)
        : base(() => service.MusicVolume, service.Device.MixFormat.SampleRate)
    {
        decoder = stream.Open(OutputSampleRate);
        duration = decoder.GetDurationSeconds();
    }

    protected override void SeekForPlay(int order) => SetPositionSeconds(0);
    public override double GetDurationSeconds() => duration;
    public override double GetPositionSeconds()
    {
        double seconds = origin + read / (double)OutputSampleRate;
        return Loop ? seconds % duration : Math.Min(seconds, duration);
    }

    public override bool SetPositionSeconds(double seconds)
    {
        if (!double.IsFinite(seconds)) return false;
        origin = Math.Clamp(seconds, 0, duration);
        read = written = 0;
        ended = false;
        seek = true;
        return true;
    }

    internal void Fill()
    {
        if (!IsPlaying || ended) return;
        if (seek)
        {
            decoder.Play(Loop);
            if (origin != 0 && !decoder.SetPositionSeconds(origin))
                throw new InvalidDataException("Unable to position compressed stream.");
            seek = false;
        }
        long limit = Volatile.Read(ref read) + Capacity;
        while (written + Block <= limit)
        {
            Array.Clear(scratch, 0, scratch.Length);
            int frames = decoder.ReadFrames(scratch, Block);
            // Only the final block can be short. Every other write starts at a block boundary.
            Array.Copy(scratch, 0, ring, (int)(written % Capacity) * 2, frames * 2);
            Volatile.Write(ref written, written + frames);
            if (frames < Block || !decoder.IsActive) { ended = true; break; }
        }
    }

    public override void MixInto(float[] destination, int frameCount)
    {
        if (!IsActive) return;
        bool final = ended;
        long next = read;
        long available = Volatile.Read(ref written);
        int count = (int)Math.Min(available - next, frameCount);
        float gain = CurrentGain();
        for (int i = 0; i < count; i++, next++)
        {
            int index = (int)(next % Capacity) * 2;
            destination[2 * i] += ring[index] * gain;
            destination[2 * i + 1] += ring[index + 1] * gain;
        }
        Volatile.Write(ref read, next);
        if (final && next == available) Stop();
        else if (count < frameCount) Interlocked.Increment(ref underruns);
    }

    public override void Dispose() => decoder.Dispose();
}
