namespace WindEngine
{
    public interface IMusicDecoder
    {
        string Format { get; }

        MusicPlayback Create(int trackId, ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate);
    }

    public sealed class MusicDecoderRegistry
    {
        private readonly Dictionary<string, IMusicDecoder> decoders = new(StringComparer.OrdinalIgnoreCase);
        public void Register(IMusicDecoder decoder)
        {
            ArgumentNullException.ThrowIfNull(decoder);
            ArgumentException.ThrowIfNullOrWhiteSpace(decoder.Format);
            this.decoders.Add(Normalize(decoder.Format), decoder);
        }

        public IMusicDecoder Get(string format) => this.decoders.TryGetValue(Normalize(format), out IMusicDecoder decoder) ? decoder : throw new NotSupportedException($"No music decoder registered for '{format}'.");
        public static MusicDecoderRegistry CreateDefault()
        {
            MusicDecoderRegistry registry = new();
            registry.Register(new VorbisMusicDecoder());
            registry.Register(new WaveMusicDecoder());
            registry.Register(new Mp3MusicDecoder());
            return registry;
        }

        private static string Normalize(string format) => (format ?? "").TrimStart('.');
    }

    public sealed class VorbisMusicDecoder : IMusicDecoder
    {
        public string Format => "ogg";

        public MusicPlayback Create(int trackId, ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate) => new VorbisMusicPlayback(trackId, data, masterVolume, sampleRate);
    }
}
