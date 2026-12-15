using WindEngine.Audio.Tracker.Decoder;
using WindEngine.Audio.Decoding;

namespace WindEngine.Audio.Tracker
{
    /// <summary>Registers a managed decoder for one tracker file extension.</summary>
    public sealed class TrackerMusicDecoder : IMusicDecoder
    {
        private const int MaxModuleBytes = 256 * 1024 * 1024;
        private static readonly string[] formats = ["mo3", "xm", "it", "mod", "s3m", "mtm"];

        public TrackerMusicDecoder(string format)
        {
            PortableLibraryCompat.ThrowIfNullOrWhiteSpace(format);
            Format = format.TrimStart('.').ToLowerInvariant();
            if (!formats.Contains(Format))
            {
                throw new ArgumentException($"Unknown tracker format '{format}'.", nameof(format));
            }
        }

        public string Format { get; }

        public static void RegisterAll(MusicDecoderRegistry registry)
        {
            PortableLibraryCompat.ThrowIfNull(registry);
            foreach (string format in formats)
            {
                registry.Register(new TrackerMusicDecoder(format));
            }
        }

        public MusicPlayback Create(ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate) =>
            CreatePlayback(Decode(data), masterVolume, sampleRate);

        /// <summary>Parse the score and decode its samples once for any number of playback cursors.</summary>
        public Mo3Module Decode(ReadOnlyMemory<byte> data)
        {
            if (data.Length > MaxModuleBytes)
            {
                throw new InvalidDataException("Tracker module exceeds the 256 MiB input limit.");
            }

            return Format switch
            {
                "mo3" => Mo3Module.Load(data),
                "xm" => TrackerXmLoader.Load(data),
                "it" => TrackerItLoader.Load(data),
                "mod" => TrackerModLoader.Load(data),
                "s3m" => TrackerS3mLoader.Load(data),
                "mtm" => TrackerMtmLoader.Load(data),
                _ => throw new InvalidOperationException($"No loader for {Format}.")
            };
        }

        /// <summary>Start with independent transport and mixer state over a previously decoded module.</summary>
        public static MusicPlayback CreatePlayback(Mo3Module module, Func<double> masterVolume, int sampleRate)
        {
            PortableLibraryCompat.ThrowIfNull(module);
            return new Mo3MusicPlayback(module, masterVolume, sampleRate);
        }
    }
}
