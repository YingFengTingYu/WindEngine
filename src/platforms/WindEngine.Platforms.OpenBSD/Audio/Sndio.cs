using System.Runtime.InteropServices;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.OpenBSD.Audio;

internal static unsafe class Sndio
{
    private const string Lib = "libsndio.so";
    internal const int Input = 1, Output = 4;
    [StructLayout(LayoutKind.Sequential)]
    internal struct Parameters
    {
        internal uint Bits, Bytes, Signed, LittleEndian, Msb, RecordChannels, PlayChannels, Rate, Buffer, Xrun, Round, AppBuffer;
        private fixed uint Reserved[3];
        private uint Magic;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PollDescriptor { internal int Descriptor; internal short Events, Returned; }

    internal static bool Available()
    {
        if (!OpenBSDInterop.TryLoad(Lib, out var library)) return false;
        OpenBSDInterop.Free(library);
        return true;
    }

    internal static nint TryOpen(bool capture, ref int rate, int channels)
    {
        nint handle = sio_open("default", capture ? 2u : 1u, 1);
        if (handle == 0) return 0;
        bool started = false;
        try
        {
            Parameters par = default;
            sio_initpar(&par);
            par.Bits = 16;
            par.Bytes = 2;
            par.Signed = 1;
            par.LittleEndian = BitConverter.IsLittleEndian ? 1u : 0;
            par.Rate = (uint)rate;
            par.AppBuffer = 2048;
            if (capture) par.RecordChannels = (uint)channels; else par.PlayChannels = (uint)channels;
            if (sio_setpar(handle, &par) == 0 || sio_getpar(handle, &par) == 0 || par.Bits != 16 || par.Bytes != 2 ||
                par.Signed != 1 || par.LittleEndian != (BitConverter.IsLittleEndian ? 1u : 0) ||
                (capture ? par.RecordChannels : par.PlayChannels) != channels ||
                par.Rate is 0 or > 384000 || sio_start(handle) == 0) return 0;
            rate = (int)par.Rate;
            started = true;
            return handle;
        }
        finally { if (!started) sio_close(handle); }
    }

    internal static bool Ready(nint handle, int events, int waitMilliseconds)
    {
        int capacity = sio_nfds(handle);
        if (capacity is < 1 or > 64) return false;
        PollDescriptor* descriptors = stackalloc PollDescriptor[capacity];
        int count = sio_pollfd(handle, descriptors, events);
        return count > 0 && count <= capacity && poll(descriptors, (uint)count, waitMilliseconds) > 0 &&
            (sio_revents(handle, descriptors) & events) != 0;
    }
    internal static void Close(nint handle)
    {
        try { if (sio_eof(handle) == 0) sio_flush(handle); }
        catch (EntryPointNotFoundException) { }
        finally { sio_close(handle); }
    }

    [DllImport("libc")] private static extern int poll(PollDescriptor* fds, uint count, int milliseconds);
    [DllImport(Lib)] private static extern nint sio_open(string name, uint mode, int nonblock);
    [DllImport(Lib)] private static extern void sio_initpar(Parameters* parameters);
    [DllImport(Lib)] private static extern int sio_setpar(nint handle, Parameters* parameters);
    [DllImport(Lib)] private static extern int sio_getpar(nint handle, Parameters* parameters);
    [DllImport(Lib)] private static extern int sio_start(nint handle);
    [DllImport(Lib)] private static extern int sio_nfds(nint handle);
    [DllImport(Lib)] private static extern int sio_pollfd(nint handle, PollDescriptor* descriptors, int events);
    [DllImport(Lib)] private static extern int sio_revents(nint handle, PollDescriptor* descriptors);
    [DllImport(Lib)] private static extern void sio_close(nint handle);
    [DllImport(Lib)] private static extern int sio_flush(nint handle);
    [DllImport(Lib)] internal static extern int sio_eof(nint handle);
    [DllImport(Lib)] internal static extern nuint sio_read(nint handle, void* output, nuint length);
    [DllImport(Lib)] internal static extern nuint sio_write(nint handle, void* input, nuint length);
}

internal sealed unsafe class SndioPlayback : BufferedAudioDevice, IDisposable
{
    private const int Rate = 48000, Channels = 2, Frames = 512;
    private readonly BufferedPcmBus music = new(new AudioFormat(Rate, Channels), Frames, Rate / 8,
        Rate / 4 + Frames, useBackgroundThread: true);
    private readonly AudioOutputLimiter limiter = new(Rate);
    private readonly ManualResetEventSlim stop = new();
    private readonly Thread worker;
    private int disposed;
    protected override IMusicBus Music => music;
    public override AudioFormat MixFormat => new(Rate, Channels);

    private SndioPlayback()
    {
        worker = new Thread(Run) { Name = "WindEngine OpenBSD playback", IsBackground = true };
        try { worker.Start(); }
        catch { music.Dispose(); stop.Dispose(); throw; }
    }

    internal static SndioPlayback TryCreate() => Sndio.Available() ? new() : null;

    private void Run()
    {
        try
        {
            float[] mix = new float[Frames * Channels];
            short[] pcm = new short[mix.Length];
            while (!stop.IsSet)
            {
                int rate = Rate;
                nint handle = Sndio.TryOpen(false, ref rate, Channels);
                if (handle != 0)
                {
                    try { if (rate == Rate) Play(handle, mix, pcm); }
                    finally { Sndio.Close(handle); }
                }
                stop.Wait(1500);
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        { System.Diagnostics.Debug.WriteLine(error); }
        finally { music.Dispose(); }
    }

    private void Play(nint handle, float[] mix, short[] pcm)
    {
        fixed (short* samples = pcm)
            while (!stop.IsSet)
            {
                // Let the audio device govern the rate; do not advance a voice if sndio is disconnected.
                if (!Sndio.Ready(handle, Sndio.Output, 12))
                {
                    if (Sndio.sio_eof(handle) != 0) return;
                    stop.Wait(1);
                    continue;
                }
                BclCompat.Clear(mix);
                MixInto(mix, Frames);
                limiter.ConvertToPcm16(mix, pcm, Frames);
                int offset = 0, length = pcm.Length * sizeof(short);
                while (offset < length && !stop.IsSet)
                {
                    nuint written = Sndio.sio_write(handle, (byte*)samples + offset, (nuint)(length - offset));
                    if (written > 0) { offset += (int)written; continue; }
                    if (Sndio.sio_eof(handle) != 0) return;
                    if (!Sndio.Ready(handle, Sndio.Output, 12)) stop.Wait(1);
                }
            }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Set();
        // Native device negotiation is on a background worker. A stuck server must not block exit.
        if (worker.Join(TimeSpan.FromSeconds(2))) stop.Dispose();
    }
}

internal sealed unsafe class SndioMicrophone(nint handle, int rate) : IMicrophoneCapture
{
    private nint descriptor = handle;
    private int partial = -1;
    internal static bool IsAvailable() => Sndio.Available();

    internal static Task<IMicrophoneCapture> OpenAsync() => Task.Run<IMicrophoneCapture>(() =>
    {
        int rate = 48000;
        nint handle = Sndio.TryOpen(true, ref rate, 1);
        return handle == 0 ? throw new IOException("Cannot open the default sndio capture device.") : new SndioMicrophone(handle, rate);
    });

    public int SampleRate => rate;

    public int Read(Span<short> destination)
    {
        nint handle = descriptor;
        BclCompat.ThrowIfDisposed(handle == 0, this);
        if (destination.IsEmpty) return 0;
        Span<byte> bytes = MemoryMarshal.AsBytes(destination);
        int prefix = partial < 0 ? 0 : 1;
        if (prefix != 0) bytes[0] = (byte)partial;
        fixed (byte* data = bytes)
        {
            nuint count = Sndio.Ready(handle, Sndio.Input, 0) ?
                Sndio.sio_read(handle, data + prefix, (nuint)(bytes.Length - prefix)) : 0;
            if (count == 0)
            {
                if (Sndio.sio_eof(handle) != 0) throw new IOException("OpenBSD sndio lost the default capture device.");
                return 0;
            }
            int total = (int)count + prefix;
            partial = (total & 1) == 0 ? -1 : bytes[total - 1];
            return total / sizeof(short);
        }
    }

    public void Dispose()
    {
        nint handle = Interlocked.Exchange(ref descriptor, IntPtr.Zero);
        if (handle != 0) Sndio.Close(handle);
    }
}
