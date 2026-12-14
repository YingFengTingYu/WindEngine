using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

/// <summary>Optional native ALSA fallback; this uses libasound installed by the system.</summary>
internal sealed unsafe class AlsaPcm : IDisposable
{
    private const string Library = "libasound.so.2";
    private const int NonBlocking = 1, Playback = 0, Capture = 1, Interleaved = 3;
    private nint handle;

    internal static bool IsAvailable()
    {
        if (!NativeLibrary.TryLoad(Library, out nint library)) return false;
        NativeLibrary.Free(library);
        return true;
    }

    private AlsaPcm(nint handle) => this.handle = handle;

    internal static AlsaPcm TryOpen(bool capture, int sampleRate, int channels)
    {
        nint device = 0;
        try
        {
            if (Native.snd_pcm_open(out device, "default", capture ? Capture : Playback, NonBlocking) < 0)
                return null;
            int format = Native.snd_pcm_format_value(BitConverter.IsLittleEndian ? "S16_LE" : "S16_BE");
            if (format < 0 || Native.snd_pcm_set_params(device, format, Interleaved, (uint)channels, (uint)sampleRate, 1, 80000) < 0)
                return null;
            var endpoint = new AlsaPcm(device);
            device = 0;
            return endpoint;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally { if (device != 0) Native.snd_pcm_close(device); }
    }

    internal int Write(ReadOnlySpan<short> interleaved, int frames)
    {
        fixed (short* data = &BclCompat.PinReadOnly(interleaved))
            return Check(Native.snd_pcm_writei(handle, data, (nuint)frames));
    }

    internal int Read(Span<short> mono)
    {
        fixed (short* data = mono)
            return Check(Native.snd_pcm_readi(handle, data, (nuint)mono.Length));
    }

    private int Check(nint frames)
    {
        if (frames >= 0) return checked((int)frames);
        if (frames is -4 or -11) return 0; // EINTR/EAGAIN
        if (frames is -32 or -86 && Native.snd_pcm_prepare(handle) >= 0) return 0; // XRUN/suspend
        throw new IOException($"ALSA PCM I/O failed ({frames}).");
    }

    public void Dispose()
    {
        nint device = Interlocked.Exchange(ref handle, IntPtr.Zero);
        if (device != 0)
        {
            try { Native.snd_pcm_drop(device); }
            finally { Native.snd_pcm_close(device); }
        }
    }

    private static class Native
    {
        [DllImport(Library)] internal static extern int snd_pcm_open(out nint pcm, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int stream, int mode);
        [DllImport(Library)] internal static extern int snd_pcm_close(nint pcm);
        [DllImport(Library)] internal static extern int snd_pcm_drop(nint pcm);
        [DllImport(Library)] internal static extern int snd_pcm_prepare(nint pcm);
        [DllImport(Library)] internal static extern int snd_pcm_format_value([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(Library)] internal static extern int snd_pcm_set_params(nint pcm, int format, int access, uint channels, uint rate, int softResample, uint latency);
        [DllImport(Library)] internal static extern nint snd_pcm_writei(nint pcm, void* buffer, nuint frames);
        [DllImport(Library)] internal static extern nint snd_pcm_readi(nint pcm, void* buffer, nuint frames);
    }
}
