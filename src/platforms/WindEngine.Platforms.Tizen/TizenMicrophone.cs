using System.Buffers.Binary;
using Tizen.Multimedia;
using WindEngine.Audio.Devices;

namespace WindEngine.Platforms.Tizen;

// The native callback copies only complete samples into a bounded PCM ring.
internal sealed class TizenMicrophone : IMicrophoneCapture
{
    private readonly AsyncAudioCapture capture;
    private readonly object gate = new();
    private readonly short[] ring = new short[48000];
    private int first, count;
    private bool closed;
    public int SampleRate => 48000;

    public TizenMicrophone()
    {
        capture = new AsyncAudioCapture(SampleRate, AudioChannel.Mono, AudioSampleType.S16Le);
        try
        {
            capture.DataAvailable += OnData;
            capture.Prepare();
        }
        catch
        {
            capture.DataAvailable -= OnData;
            capture.Dispose();
            throw;
        }
    }

    private void OnData(object sender, AudioDataAvailableEventArgs args)
    {
        ReadOnlySpan<byte> bytes = args.Data;
        lock (gate)
        {
            if (closed) return;
            int samples = bytes.Length / 2;
            int skip = Math.Max(0, samples - ring.Length);
            int drop = Math.Max(0, count + samples - skip - ring.Length);
            first = (first + drop) % ring.Length;
            count -= drop;
            for (int i = skip; i < samples; i++)
            {
                ring[(first + count) % ring.Length] = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(i * 2, 2));
                count++;
            }
        }
    }

    public int Read(Span<short> destination)
    {
        lock (gate)
        {
            int samples = Math.Min(destination.Length, count);
            int contiguous = Math.Min(samples, ring.Length - first);
            ring.AsSpan(first, contiguous).CopyTo(destination);
            ring.AsSpan(0, samples - contiguous).CopyTo(destination[contiguous..]);
            first = (first + samples) % ring.Length;
            count -= samples;
            return samples;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            count = 0;
        }
        capture.DataAvailable -= OnData;
        try { capture.Unprepare(); }
        finally { capture.Dispose(); }
    }
}
