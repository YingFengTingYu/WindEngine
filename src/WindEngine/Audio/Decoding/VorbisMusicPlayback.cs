#nullable enable annotations
using WindEngine.IO;
using NVorbis;

namespace WindEngine.Audio.Decoding;

public sealed class VorbisMusicDecoder : IMusicDecoder
{
    public string Format => "ogg";
    public MusicPlayback Create(ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate) =>
        new VorbisMusicPlayback(data, masterVolume, sampleRate);
}

internal sealed class VorbisMusicPlayback : StreamingMusicPlayback
{
    private readonly VorbisReader reader;

    public VorbisMusicPlayback(ReadOnlyMemory<byte> data, Func<double> volume, int outputRate)
        : this(new ReadOnlyMemoryStream(data), volume, outputRate) { }

    internal VorbisMusicPlayback(Stream stream, Func<double> volume, int outputRate) : base(volume, outputRate)
    {
        try
        {
            reader = new VorbisReader(stream, true) { ClipSamples = false };
            Initialize(reader.Channels, reader.SampleRate, reader.TotalSamples);
        }
        catch
        {
            if (reader == null) stream.Dispose();
            else reader.Dispose();
            throw;
        }
    }

    protected override int ReadSamples(float[] destination, int count) => reader.ReadSamples(destination, 0, count);

    protected override long SeekReader(long frame)
    {
        long anchor = frame;
        long backoff = reader.SampleRate;
        while (true)
        {
            try
            {
                reader.SamplePosition = anchor;
                return anchor;
            }
            catch (InvalidDataException) when (anchor > 0)
            {
                // Trimmed final pages may require decoding forward from an earlier page.
                anchor = Math.Max(0, frame - backoff);
                backoff = Math.Min(frame, backoff * 2);
            }
        }
    }

    protected override void CloseReader() => reader.Dispose();
}
