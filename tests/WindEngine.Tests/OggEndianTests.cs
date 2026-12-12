using WindEngine.Audio.Decoding;
using NVorbis;
using WindEngine;

internal static class OggEndianTests
{
    public static void Run()
    {
        // Synthetic 440 Hz mono sine, 48 kHz, three seconds, spanning several Ogg pages.
        byte[] file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", "ogg-endian.ogg"));
        const int rate = 48000;
        var pcm = OggPcmDecoder.DecodeNative(file) ?? throw new InvalidOperationException("Cannot decode Ogg fixture.");
        Check(pcm.Format.SampleRate == rate && pcm.Format.ChannelCount == 1 && pcm.FrameCount == 3 * rate,
              "Unexpected Ogg PCM format or length.");
        int peak = 0;
        foreach (short sample in pcm.Samples)
            peak = Math.Max(peak, Math.Abs((int)sample));
        Check(peak > 1000, "Ogg fixture decoded as silence.");

        using var seekable = new VorbisReader(new MemoryStream(file, writable: false));
        Check(seekable.TotalSamples == 3 * rate, "Ogg granule count must match the fixture.");
        float[] sequential = new float[3 * rate];
        Check(ReadAll(seekable, sequential) == sequential.Length, "Sequential decode ended early.");
        const int afterPageBoundary = 50000;
        seekable.SamplePosition = afterPageBoundary;
        float[] window = new float[256];
        Check(ReadAll(seekable, window) == window.Length, "Ogg seek yielded an incomplete window.");
        Check(window.AsSpan().SequenceEqual(sequential.AsSpan(afterPageBoundary, window.Length)),
              "Ogg seek did not land at the requested sample.");

        using var forward = new VorbisReader(new ForwardOnlyStream(file));
        float[] streamed = new float[sequential.Length];
        Check(ReadAll(forward, streamed) == streamed.Length &&
              forward.ReadSamples(window, 0, window.Length) == 0,
              "Forward-only Ogg must read through the last page and reach EOF.");
        Check(streamed.AsSpan().SequenceEqual(sequential), "Forward-only PCM disagrees with sequential decode.");
    }

    private static int ReadAll(VorbisReader reader, float[] samples)
    {
        int written = 0;
        while (written < samples.Length)
        {
            int count = reader.ReadSamples(samples, written, samples.Length - written);
            if (count == 0) break;
            written += count;
        }
        return written;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class ForwardOnlyStream(byte[] data) : Stream
    {
        private readonly MemoryStream source = new(data, writable: false);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => source.Read(buffer);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) source.Dispose();
            base.Dispose(disposing);
        }
    }
}
