#nullable enable annotations
using WindEngine.IO;
using NLayer;

namespace WindEngine.Audio.Decoding;

public sealed class Mp3MusicDecoder : IMusicDecoder
{
    public string Format => "mp3";
    public MusicPlayback Create(ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate) =>
        new Mp3MusicPlayback(data, masterVolume, sampleRate);
}

internal sealed class Mp3MusicPlayback : StreamingMusicPlayback
{
    private readonly Stream stream;
    private readonly MpegFile reader;
    private readonly int frameBytes;

    public Mp3MusicPlayback(ReadOnlyMemory<byte> data, Func<double> volume, int outputRate)
        : this(new ReadOnlyMemoryStream(data), volume, outputRate) { }

    internal Mp3MusicPlayback(Stream input, Func<double> volume, int outputRate) : base(volume, outputRate)
    {
        stream = input;
        try
        {
            reader = new MpegFile(stream);
            if (reader.Channels is not (1 or 2)) throw new InvalidDataException("Invalid MP3 audio format.");
            frameBytes = sizeof(float) * reader.Channels;
            Initialize(reader.Channels, reader.SampleRate, reader.Length / frameBytes);
        }
        catch
        {
            CloseReader();
            throw;
        }
    }

    protected override int ReadSamples(float[] destination, int count) => reader.ReadSamples(destination, 0, count);
    protected override long SeekReader(long frame)
    {
        reader.Position = frame * frameBytes;
        return reader.Position / frameBytes;
    }

    protected override void CloseReader()
    {
        reader?.Dispose();
        stream.Dispose();
    }
}
