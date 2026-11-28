using WindEngine.Audio.Mo3;

namespace WindEngine
{
    public sealed class Mo3MusicDecoder : IMusicDecoder
    {
        public string Format => "mo3";

        public MusicPlayback Create(int trackId, ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate) => new Mo3MusicPlayback(trackId, data, Mo3Module.Load(data), masterVolume, sampleRate);
    }
}
