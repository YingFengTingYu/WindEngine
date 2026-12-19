using AudioToolbox;
using System.Runtime.InteropServices;
using WindEngine.Audio.Devices;

namespace WindEngine.Platforms.visionOS.Audio;

internal sealed class AppleInputQueue : IMicrophoneCapture
{
    private readonly MicrophoneBuffer samples = new(44100);
    private AudioQueue? queue;

    public int SampleRate => 44100;

    public AppleInputQueue()
    {
        AudioSession.SetRecording(true);
        try
        {
            queue = AudioQueue.StartInput(AudioSession.Pcm(signed16: true), 2048, 3,
                buffer => samples.Write(MemoryMarshal.Cast<byte, short>(buffer)));
        }
        catch
        {
            AudioSession.SetRecording(false);
            throw;
        }
    }

    public int Read(Span<short> destination)
    {
        if (queue?.CallbackError is { } failure) throw new IOException("Audio Queue capture failed.", failure);
        return samples.Read(destination);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref queue, null) is not { } current) return;
        try { current.Dispose(); }
        finally { AudioSession.SetRecording(false); }
    }
}
