using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine;

namespace WindEngine.Audio.Interactive;

internal static class PreparedAudioDecoder
{
    internal static Pcm16SoundBuffer? Decode(ReadOnlyMemory<byte> encoded, AudioFormat? target = null)
    {
        if (OggPcmDecoder.IsOgg(encoded.Span))
            return target is { } format ? OggPcmDecoder.Decode(encoded, format) : OggPcmDecoder.DecodeNative(encoded);
        return target is { } waveFormat ? WavPcmDecoder.Decode(encoded, waveFormat) : WavPcmDecoder.DecodeNative(encoded);
    }
}
