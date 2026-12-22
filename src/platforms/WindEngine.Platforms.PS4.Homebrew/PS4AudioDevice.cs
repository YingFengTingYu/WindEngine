using OpenOrbis;
using static OpenOrbis.AudioOut;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>Blocking SceAudioOut main port. The decoder and output thread are owned by the host.</summary>
internal sealed unsafe class PS4AudioDevice : BufferedAudioDevice, IDisposable
{
    private const int Rate = 48000;
    private const int Frames = 512;
    private const int Channels = 2;
    private const int Samples = Frames * Channels;

    private readonly int port;
    private readonly bool muteOutput;
    private readonly BufferedPcmBus music;
    private readonly Thread output;
    private readonly AudioOutputLimiter limiter = new(Rate);
    private Exception failure;
    private volatile bool active = true;
    private volatile bool stopping;
    private long submittedFrames;
    private long nonSilentFrames;

    protected override IMusicBus Music => music;
    public override AudioFormat MixFormat => new(Rate, Channels);
    internal long SubmittedFrames => Volatile.Read(ref submittedFrames);
    internal long NonSilentFrames => Volatile.Read(ref nonSilentFrames);

    internal PS4AudioDevice(bool muteOutput = false)
    {
        this.muteOutput = muteOutput;
        int init = sceAudioOutInit();
        // The library is initialized once per process. Closing the last port
        // does not terminate it, so a second host can reopen the output.
        if (init != ORBIS_AUDIO_OUT_ERROR_ALREADY_INIT) Check(init, nameof(sceAudioOutInit));
        port = sceAudioOutOpen(UserService.ORBIS_USER_SERVICE_USER_ID_SYSTEM,
            OrbisAudioOutPort.ORBIS_AUDIO_OUT_PORT_TYPE_MAIN, 0, Frames, Rate,
            (uint)OrbisAudioOutParam.ORBIS_AUDIO_OUT_PARAM_FORMAT_S16_STEREO);
        Check(port, nameof(sceAudioOutOpen));
        try
        {
            music = new BufferedPcmBus(MixFormat, Frames, Frames * 8, Frames * 16, useBackgroundThread: true);
            output = new Thread(OutputLoop) { IsBackground = true, Name = "PS4 audio" };
            output.Start();
        }
        catch
        {
            try { music?.Dispose(); }
            finally { sceAudioOutClose(port); }
            throw;
        }
    }

    internal void SetActive(bool value) => active = value;

    internal void CheckHealth()
    {
        if (Volatile.Read(ref failure) is { } error)
            throw new IOException("PS4 audio output failed.", error);
    }

    public override void PumpAudio()
    {
        CheckHealth();
        base.PumpAudio();
    }

    private void OutputLoop()
    {
        try
        {
            var mix = new float[Samples];
            // Keep the last block intact until the next blocking submission.
            // Drain before the worker releases either block, even on failure.
            short* pcm = stackalloc short[Samples * 2];
            int offset = 0;
            try
            {
                while (!stopping)
                {
                    Array.Clear(mix);
                    if (active) MixInto(mix, Frames);
                    Span<short> block = new(pcm + offset, Samples);
                    limiter.ConvertToPcm16(mix, block, Frames);
                    int nonSilent = 0;
                    for (int i = 0; i < Samples; i += Channels)
                        if ((block[i] | block[i + 1]) != 0) nonSilent++;

                    // A muted test still exercises the decoder, mixer and limiter.
                    if (muteOutput) block.Clear();
                    Check(sceAudioOutOutput(port, pcm + offset), nameof(sceAudioOutOutput));
                    Interlocked.Add(ref nonSilentFrames, nonSilent);
                    Interlocked.Add(ref submittedFrames, Frames);
                    offset ^= Samples;
                }
            }
            finally { Check(sceAudioOutOutput(port, null), "sceAudioOutOutput drain"); }
        }
        catch (Exception error) { Volatile.Write(ref failure, error); }
    }

    public void Dispose()
    {
        if (stopping) return;
        stopping = true;
        output.Join();
        try { music.Dispose(); }
        finally { Check(sceAudioOutClose(port), nameof(sceAudioOutClose)); }
        CheckHealth();
    }

    private static void Check(int result, string operation)
    {
        if (result < 0) throw new IOException($"{operation} returned 0x{result:x8}.");
    }
}
