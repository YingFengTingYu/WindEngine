using WindEngine.Audio.Devices;

namespace WindEngine.Platforms.Haiku;

internal sealed unsafe class HaikuMicrophone : IMicrophoneCapture
{
    private readonly delegate* unmanaged[Cdecl]<int, short*, int, int> native;
    private bool disposed;

    private HaikuMicrophone(delegate* unmanaged[Cdecl]<int, short*, int, int> native, int sampleRate)
    {
        this.native = native;
        SampleRate = sampleRate;
    }

    internal static bool IsAvailable(HaikuNative native) =>
        native.Microphone != null && native.Microphone(3, null, 0) > 0;

    internal static Task<IMicrophoneCapture> OpenAsync(HaikuNative native)
    {
        // The host invokes this only in response to the game's explicit Microphone.StartAsync.
        int rate = native.Microphone(0, null, 0);
        return rate > 0
            ? Task.FromResult<IMicrophoneCapture>(new HaikuMicrophone(native.Microphone, rate))
            : Task.FromException<IMicrophoneCapture>(new IOException(rate == -2
                ? "The Haiku input uses an unsupported audio format."
                : "Could not start the Haiku default audio input."));
    }

    public int SampleRate { get; }

    public int Read(Span<short> destination)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (destination.IsEmpty) return 0;
        fixed (short* samples = destination)
        {
            int count = native(1, samples, destination.Length);
            return count >= 0 ? count : throw new IOException("Haiku audio capture stopped.");
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        native(2, null, 0);
    }
}
