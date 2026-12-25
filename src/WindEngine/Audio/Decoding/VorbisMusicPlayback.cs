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

    internal VorbisMusicPlayback(Stream stream, Func<double> volume, int outputRate, bool score = false) : base(volume, outputRate)
    {
        try
        {
            // Match OggPcmDecoder's clipping for PCM16 scores. Their authored
            // timeline does not require TotalSamples, which walks every Ogg page.
            reader = new VorbisReader(stream, true) { ClipSamples = score };
            Initialize(reader.Channels, reader.SampleRate, score ? long.MaxValue : reader.TotalSamples);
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
            catch (ArgumentOutOfRangeException) when (anchor > 0 && anchor >= reader.TotalSamples)
            {
                reader.SamplePosition = reader.TotalSamples;
                return reader.TotalSamples;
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
