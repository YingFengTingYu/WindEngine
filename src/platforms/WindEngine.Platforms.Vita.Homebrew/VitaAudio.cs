using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.Vita.Homebrew;

internal sealed unsafe class VitaAudio : BufferedAudioDevice, IDisposable
{
    private const int Frames = 1024;
    private readonly int port;
    private readonly BufferedPcmBus music;
    private readonly Thread thread;
    private readonly AudioOutputLimiter limiter = new(48000);
    private volatile bool stopped;
    private Exception failure;
    private readonly Action<ReadOnlySpan<short>> audioSubmitted;
    internal volatile bool Active = true;
    protected override IMusicBus Music => music;
    public override AudioFormat MixFormat => new(48000, 2);

    internal VitaAudio(Action<ReadOnlySpan<short>> audioSubmitted)
    {
        this.audioSubmitted = audioSubmitted;
        port = sceAudioOutOpenPort(SceAudioOutPortType.SCE_AUDIO_OUT_PORT_TYPE_MAIN, Frames, 48000,
            SceAudioOutMode.SCE_AUDIO_OUT_MODE_STEREO);
        Check(port, "Open output");
        try
        {
            music = new BufferedPcmBus(MixFormat, Frames, Frames * 6, Frames * 12, true);
            thread = new Thread(Output) { Name = "Vita audio output", IsBackground = true };
            thread.Start();
        }
        catch
        {
            music?.Dispose();
            sceAudioOutReleasePort(port);
            throw;
        }
    }

    internal static void Check(int result, string operation)
    {
        if (result < 0) throw new IOException($"{operation} returned 0x{result:x8}");
    }

    private void Output()
    {
        try
        {
            var mix = new float[Frames * 2];
            // sceAudioOutOutput can retain the most recently submitted block.
            var pcm = new short[Frames * 4];
            fixed (short* samples = pcm)
            {
                int offset = 0;
                while (!stopped)
                {
                    Array.Clear(mix);
                    if (Active) MixInto(mix, Frames);
                    var block = pcm.AsSpan(offset, Frames * 2);
                    limiter.ConvertToPcm16(mix, block, Frames);
                    Check(sceAudioOutOutput(port, samples + offset), "Output");
                    audioSubmitted?.Invoke(block);
                    offset ^= Frames * 2;
                }
                Check(sceAudioOutOutput(port, null), "Drain");
            }
        }
        catch (Exception e) { Volatile.Write(ref failure, e); }
    }

    internal void CheckHealth()
    {
        if (Volatile.Read(ref failure) is { } error) throw new IOException("Vita audio output failed", error);
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        thread.Join();
        try { music.Dispose(); }
        finally { sceAudioOutReleasePort(port); }
        CheckHealth();
    }
}

internal sealed unsafe class VitaMicrophone : IMicrophoneCapture
{
    private const int Frames = 512;
    private readonly int port;
    private readonly Thread worker;
    private readonly MicrophoneBuffer samples = new(16000);
    private volatile bool stopping;
    private volatile int error;
    public int SampleRate => 16000;

    internal VitaMicrophone()
    {
        port = sceAudioInOpenPort(SceAudioInPortType.SCE_AUDIO_IN_PORT_TYPE_VOICE, Frames, SampleRate,
            SceAudioInParam.SCE_AUDIO_IN_PARAM_FORMAT_S16_MONO);
        VitaAudio.Check(port, "Open microphone");
        try
        {
            worker = new Thread(Capture) { Name = "Vita microphone", IsBackground = true };
            worker.Start();
        }
        catch { sceAudioInReleasePort(port); throw; }
    }

    private void Capture()
    {
        short* data = stackalloc short[Frames];
        while (!stopping)
        {
            int result = sceAudioInInput(port, data);
            if (result < 0) { error = result; return; }
            samples.Write(new ReadOnlySpan<short>(data, Frames));
        }
    }

    public int Read(Span<short> destination)
    {
        ObjectDisposedException.ThrowIf(stopping, this);
        VitaAudio.Check(error, "Microphone capture");
        return samples.Read(destination);
    }

    public void Dispose()
    {
        if (stopping) return;
        stopping = true;
        worker.Join();
        sceAudioInReleasePort(port);
    }
}
