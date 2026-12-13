using System.Buffers.Binary;
using Tizen.Multimedia;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.Tizen;

/// <summary>Feeds WindEngine's mixed PCM to the public TizenFX playback API.</summary>
internal sealed class TizenAudio : BufferedAudioDevice, IDisposable
{
    private const int Rate = 48000;
    private const int Frames = 480;
    private readonly BufferedPcmBus music = new(new AudioFormat(Rate, 2), Frames, Frames * 3, Frames * 6, true);
    private readonly AudioOutputLimiter limiter = new(Rate);
    private readonly AutoResetEvent wake = new(false);
    private readonly Thread worker;
    private readonly AudioPlayback output;
    private readonly object lifecycle = new();
    private bool workerFinished;
    private volatile bool closed;
    private volatile bool active = true;
    private int flushRequested;
    protected override IMusicBus Music => music;
    public override AudioFormat MixFormat { get; } = new(Rate, 2);

    private TizenAudio(AudioPlayback output)
    {
        this.output = output;
        worker = new Thread(Play) { IsBackground = true, Name = "WindEngine Tizen PCM" };
        worker.Start();
    }

    public static TizenAudio TryOpen()
    {
        AudioPlayback output = null;
        try
        {
            output = new AudioPlayback(Rate, AudioChannel.Stereo, AudioSampleType.S16Le);
            output.Prepare();
            return new TizenAudio(output);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            output?.Dispose();
            global::Tizen.Log.Warn("WindEngine", error.Message);
            return null;
        }
    }

    private void Play()
    {
        bool prepared = true;
        const int samples = Frames * 2;
        float[] mixing = new float[samples];
        short[] pcm = new short[samples];
        byte[] bytes = new byte[samples * sizeof(short)];
        byte[] remainder = null;
        try
        {
            while (!closed)
            {
                bool reset = Interlocked.Exchange(ref flushRequested, 0) != 0;
                if (!active && prepared)
                {
                    output.Unprepare();
                    prepared = false;
                }
                if (!active)
                {
                    wake.WaitOne();
                    continue;
                }
                if (!prepared)
                {
                    output.Prepare();
                    prepared = true;
                }
                else if (reset) output.Flush();

                Array.Clear(mixing);
                MixInto(mixing, Frames);
                limiter.ConvertToPcm16(mixing, pcm, Frames);
                if (BitConverter.IsLittleEndian) System.Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                else
                    for (int i = 0; i < samples; i++)
                        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * sizeof(short)), pcm[i]);

                for (int offset = 0; offset < bytes.Length && active && !closed && Volatile.Read(ref flushRequested) == 0;)
                {
                    if (offset != 0)
                    {
                        if (remainder?.Length != bytes.Length - offset) remainder = new byte[bytes.Length - offset];
                        bytes.AsSpan(offset).CopyTo(remainder);
                    }
                    byte[] buffer = offset == 0 ? bytes : remainder;
                    int count = output.Write(buffer);
                    if (count < 0 || count > buffer.Length) throw new IOException("Tizen audio returned an invalid PCM write length.");
                    if (count == 0) { wake.WaitOne(5); continue; }
                    offset += count;
                }
            }
        }
        catch (Exception error) { global::Tizen.Log.Error("WindEngine", error.ToString()); }
        finally
        {
            try { if (prepared) output.Unprepare(); }
            catch (Exception error) { global::Tizen.Log.Warn("WindEngine", error.Message); }
            finally
            {
                try { output.Dispose(); }
                catch (Exception error) { global::Tizen.Log.Warn("WindEngine", error.Message); }
                finally
                {
                    lock (lifecycle)
                    {
                        workerFinished = true;
                        if (closed) ReleaseBuffers();
                    }
                }
            }
        }
    }

    public void SetActive(bool enabled)
    {
        lock (lifecycle)
        {
            if (closed || workerFinished) return;
            active = enabled;
            music.Discard();
            Interlocked.Exchange(ref flushRequested, 1);
            wake.Set();
        }
    }

    public void Dispose()
    {
        lock (lifecycle)
        {
            if (closed) return;
            closed = true;
            if (workerFinished)
            {
                ReleaseBuffers();
                return;
            }
            wake.Set();
        }

        // The public API writes synchronously. Never make GLView shutdown wait
        // indefinitely on a firmware audio service, and never dispose a live handle here.
        if (!worker.Join(250))
            global::Tizen.Log.Warn("WindEngine", "Tizen PCM shutdown is pending on the audio worker.");
    }

    private void ReleaseBuffers()
    {
        try { music.Dispose(); }
        finally { wake.Dispose(); }
    }
}
