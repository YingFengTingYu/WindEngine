using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.Haiku;

internal sealed unsafe class HaikuAudio : BufferedAudioDevice, IDisposable
{
    private const int Rate = 48000, Frames = 480;
    private readonly HaikuNative native;
    private readonly BufferedPcmBus music = new(new AudioFormat(Rate, 2), Frames, Frames * 3, Frames * 6, true);
    private readonly AudioOutputLimiter limiter = new(Rate);
    private readonly AutoResetEvent stopped = new(false);
    private readonly Thread worker;
    private volatile bool closing;
    protected override IMusicBus Music => music;
    public override AudioFormat MixFormat { get; } = new(Rate, 2);

    private HaikuAudio(HaikuNative native)
    {
        this.native = native;
        worker = new Thread(Fill) { IsBackground = true, Name = "WindEngine Haiku PCM" };
        worker.Start();
    }

    internal static HaikuAudio TryOpen(HaikuNative native)
    {
        if (native.Audio(0, null, 0) != 0) return null;
        try { return new(native); }
        catch { native.Audio(2, null, 0); throw; }
    }

    private void Fill()
    {
        try
        {
            var mixed = new float[Frames * 2];
            var pcm = new short[Frames * 2];
            while (!closing)
            {
                Array.Clear(mixed, 0, mixed.Length);
                MixInto(mixed, Frames);
                limiter.ConvertToPcm16(mixed, pcm, Frames);
                fixed (short* samples = pcm)
                {
                    int offset = 0;
                    while (!closing && offset < pcm.Length)
                    {
                        int result = native.Audio(1, samples + offset, pcm.Length - offset);
                        if (result < 0) return;
                        offset += result;
                        if (result == 0) stopped.WaitOne(4);
                    }
                }
            }
        }
        catch (Exception error) { Console.Error.WriteLine(error); }
    }

    public void Dispose()
    {
        if (closing) return;
        closing = true;
        stopped.Set();
        worker.Join();
        native.Audio(2, null, 0);
        stopped.Dispose();
        music.Dispose();
    }
}
