#nullable enable annotations
namespace WindEngine.Audio.Decoding
{
    public interface IMusicDecoder
    {
        string Format { get; }

        MusicPlayback Create(ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate);
    }

    public sealed class MusicDecoderRegistry
    {
        private readonly Dictionary<string, IMusicDecoder> decoders = new(StringComparer.OrdinalIgnoreCase);
        public void Register(IMusicDecoder decoder)
        {
            BclCompat.ThrowIfNull(decoder);
            BclCompat.ThrowIfNullOrWhiteSpace(Normalize(decoder.Format));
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

        private static string Normalize(string format) => (format ?? "").Trim().TrimStart('.');
    }
}
