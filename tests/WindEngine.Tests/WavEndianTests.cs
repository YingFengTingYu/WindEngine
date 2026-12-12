using WindEngine.Audio.Decoding;
using WindEngine;

internal static class WavEndianTests
{
    public static void FloatPcm()
    {
        // Fixed bytes from one little-endian RIFF file: stereo IEEE float, 48 kHz,
        // with frames (0.5, -0.25), (-0.5, 0.75) and (0.25, -0.75).
        byte[] wave = Convert.FromHexString(
            "524946463C00000057415645666D7420100000000300020080BB000000DC0500080020006461746118000000" +
            "0000003F000080BE000000BF0000403F0000803E000040BF");
        var pcm = WavPcmDecoder.DecodeNative(wave)
            ?? throw new InvalidOperationException("Could not decode RIFF float PCM.");
        if (pcm.Format.SampleRate != 48000 || pcm.Format.ChannelCount != 2 || pcm.FrameCount != 3)
            throw new InvalidOperationException("Unexpected RIFF float PCM format or frame count.");
        ReadOnlySpan<short> expected = [16384, -8192, -16384, 24575, 8192, -24575];
        if (!pcm.Samples.SequenceEqual(expected))
            throw new InvalidOperationException($"Unexpected RIFF float PCM: {string.Join(", ", pcm.Samples.ToArray())}.");
    }
}
