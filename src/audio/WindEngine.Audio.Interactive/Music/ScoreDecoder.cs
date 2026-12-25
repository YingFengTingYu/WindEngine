using System.Buffers.Binary;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.Resources;

namespace WindEngine.Audio.Interactive;

// Owned by one worker. The cursor normally advances sequentially, even across
// bar boundaries. Only a trim, a jump or a loop needs a seek.
internal sealed class ScoreDecoder : IDisposable
{
    internal const int PageFrames = 8192;
    private readonly StreamingMusicPlayback decoder;
    private readonly AudioFormat format;
    private long position;
    private long end = long.MaxValue;

    internal ScoreDecoder(Stream input, AudioFormat format)
    {
        this.format = format;
        try
        {
            if (!input.CanSeek)
            {
                // Compatibility with legacy manifest providers returning a forward-only stream.
                using var bytes = ResourcePayload.ReadFrom(input);
                input.Dispose();
                input = bytes.OpenRead();
            }
            Span<byte> signature = stackalloc byte[4];
            input.ReadExactly(signature);
            input.Position = 0;
            decoder = OggPcmDecoder.IsOgg(signature)
                ? new VorbisMusicPlayback(input, static () => 1, format.SampleRate, score: true)
                : new WaveCursor(input, format.SampleRate);
            decoder.Play(false);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    internal Pcm16SoundBuffer Read(long start, float[] scratch)
    {
        if (start >= end) return new([], format, format.SampleRate);
        if (position != start)
        {
            if (!decoder.IsPlaying) decoder.Play(false);
            if (!decoder.SeekOutputFrame(start))
            {
                position = -1;
                return new([], format, format.SampleRate);
            }
        }
        Array.Clear(scratch, 0, scratch.Length);
        int frames = decoder.ReadFrames(scratch, PageFrames);
        position = start + frames;
        if (frames < PageFrames || !decoder.IsActive) end = position;
        var samples = new short[frames * 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = Pcm16SoundBuffer.Quantize(scratch[i]);
        return new(samples, format, format.SampleRate);
    }

    public void Dispose() => decoder.Dispose();

    // Decode only the requested PCM frames or the containing MS ADPCM block.
    // StreamingMusicPlayback supplies the same stereo interpolation as for Vorbis.
    private sealed class WaveCursor : StreamingMusicPlayback
    {
        private readonly Stream input;
        private readonly int kind, channels, rate, align, bits, blockFrames;
        private readonly long data, size, frames;
        private readonly byte[] bytes;
        private readonly short[] first = [], second = [];
        private long cursor;
        private Pcm16SoundBuffer? block;

        internal WaveCursor(Stream input, int outputRate) : base(static () => 1, outputRate)
        {
            this.input = input;
            Span<byte> header = stackalloc byte[12];
            input.ReadExactly(header);
            if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8))
                throw new InvalidDataException("Invalid score WAV.");
            uint fact = 0;
            while (input.Position <= input.Length - 8)
            {
                input.ReadExactly(header[..8]);
                int length = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
                if (length < 0 || length > input.Length - input.Position) break;
                long next = input.Position + length;
                if (header[..4].SequenceEqual("fmt "u8) && length >= 16)
                {
                    var fmt = new byte[Math.Min(length, 65536)];
                    input.ReadExactly(fmt);
                    int Field(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(offset));
                    kind = Field(0);
                    channels = Field(2);
                    rate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(4));
                    align = Field(12);
                    bits = Field(14);
                    if (kind == 2 && length >= 22)
                    {
                        blockFrames = Field(18);
                        int count = Field(20);
                        if (22 + count * 4 > fmt.Length) throw new InvalidDataException("Invalid ADPCM coefficients.");
                        first = new short[count];
                        second = new short[count];
                        for (int i = 0; i < count; i++)
                        {
                            first[i] = (short)Field(22 + 4 * i);
                            second[i] = (short)Field(24 + 4 * i);
                        }
                    }
                }
                else if (header[..4].SequenceEqual("fact"u8) && length >= 4)
                {
                    input.ReadExactly(header[..4]);
                    fact = BinaryPrimitives.ReadUInt32LittleEndian(header);
                }
                else if (header[..4].SequenceEqual("data"u8))
                {
                    data = input.Position;
                    size = length;
                }
                if (next == input.Length) break;
                input.Position = next + (length & 1);
            }

            if (channels < 1 || rate < 1 || align < 1 || size == 0)
                throw new InvalidDataException("Invalid WAV score format.");
            if (kind == 2)
            {
                if (channels > 2 || first.Length == 0 || blockFrames < 2 || align < channels * 7 ||
                    blockFrames > 2 + (align - channels * 7) * 2 / channels)
                    throw new InvalidDataException("Invalid MS ADPCM block.");
                frames = size / align * blockFrames;
                int tail = (int)(size % align) - 7 * channels;
                if (tail >= 0) frames += Math.Min(blockFrames, 2 + tail * 2 / channels);
                if (fact > 0) frames = Math.Min(frames, fact);
            }
            else
            {
                if (kind == 1 ? bits is not (8 or 16 or 24 or 32) : kind != 3 || bits != 32)
                    throw new InvalidDataException("Unsupported score WAV encoding.");
                if (align < channels * (bits / 8)) throw new InvalidDataException("Incomplete WAV frames.");
                frames = size / align;
            }
            bytes = new byte[kind == 2 ? align : Math.Max(align, 16384)];
            input.Position = data;
            Initialize(Math.Min(channels, 2), rate, frames);
        }

        protected override long SeekReader(long frame)
        {
            cursor = frame;
            block = null;
            input.Position = data + (kind == 2 ? frame / blockFrames : frame) * align;
            return frame;
        }

        protected override int ReadSamples(float[] destination, int count)
        {
            int width = Math.Min(2, channels);
            int take = (int)Math.Min(count / width, frames - cursor);
            if (take == 0) return 0;
            if (kind == 2)
            {
                int offset = (int)(cursor % blockFrames);
                if (block == null || offset == 0)
                {
                    int length = (int)Math.Min(align, data + size - input.Position);
                    input.ReadExactly(bytes.AsSpan(0, length));
                    block = WavPcmDecoder.DecodeMsAdpcm(bytes, 0, length, channels, rate, align, blockFrames,
                        0, first, second, new AudioFormat(rate, channels)) ?? throw new InvalidDataException("Invalid ADPCM.");
                }
                take = Math.Min(take, block.FrameCount - offset);
                for (int i = 0; i < take * width; i++) destination[i] = block.Samples[offset * width + i] / 32768f;
            }
            else
            {
                take = Math.Min(take, bytes.Length / align);
                input.ReadExactly(bytes.AsSpan(0, take * align));
                for (int i = 0; i < take; i++)
                    for (int ch = 0; ch < width; ch++)
                        destination[i * width + ch] = WavPcmDecoder.ReadSample(bytes, i * align + ch * (bits / 8), kind, bits);
            }
            cursor += take;
            return take * width;
        }

        protected override void CloseReader() => input.Dispose();
    }
}
