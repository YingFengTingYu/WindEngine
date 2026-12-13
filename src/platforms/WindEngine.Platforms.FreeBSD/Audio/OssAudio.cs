using System.Diagnostics;
using System.Runtime.InteropServices;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.FreeBSD.Audio;

/// <summary>FreeBSD kernel sound(4) through /dev/dsp and libc; no user-space audio library.</summary>
internal static unsafe class OssAudio
{
    internal const string Device = "/dev/dsp";
    internal const int Again = 35, Interrupted = 4;
    private const int NonBlocking = 0x04, CloseOnExec = 0x00100000;
    private const int Signed16 = 0x10, Signed16BE = 0x20;

    // sys/soundcard.h and sys/ioccom.h: _IOWR('P', command, int).
    internal static nuint PcmRequest(uint command) => 0xc0045000u | command;

    internal static int TryOpen(bool capture, ref int rate, int channels)
    {
        int fd = open(Device, NonBlocking | CloseOnExec | (capture ? 0 : 1));
        if (fd < 0) return -1;
        int fragment = (4 << 16) | 11; // Hint to keep the kernel latency low (~46 ms stereo).
        _ = ioctl(fd, PcmRequest(10), &fragment);
        int format = BitConverter.IsLittleEndian ? Signed16 : Signed16BE;
        int requestedFormat = format, requestedChannels = channels;
        int actualRate = rate;
        if (ioctl(fd, PcmRequest(5), &format) >= 0 && format == requestedFormat &&
            ioctl(fd, PcmRequest(6), &channels) >= 0 && channels == requestedChannels &&
            ioctl(fd, PcmRequest(2), &actualRate) >= 0 && actualRate > 0)
        {
            rate = actualRate;
            return fd;
        }
        close(fd);
        return -1;
    }

    private const string Libc = "libc.so.7";
    [DllImport(Libc, SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport(Libc, SetLastError = true)] private static extern int ioctl(int fd, nuint request, void* argument);
    [DllImport(Libc)] internal static extern int close(int fd);
    [DllImport(Libc, SetLastError = true)] internal static extern nint read(int fd, void* output, nuint size);
    [DllImport(Libc, SetLastError = true)] internal static extern nint write(int fd, void* input, nuint size);
}

internal sealed unsafe class OssPlayback : BufferedAudioDevice, IDisposable
{
    private const int Rate = 44100, Channels = 2, Frames = 512;
    private readonly BufferedPcmBus music = new(new AudioFormat(Rate, Channels), Frames, Rate / 8,
        Rate / 4 + Frames, useBackgroundThread: true);
    private readonly AudioOutputLimiter limiter = new(Rate);
    private readonly ManualResetEventSlim stop = new();
    private readonly Thread worker;
    private int disposed;

    protected override IMusicBus Music => music;
    public override AudioFormat MixFormat => new(Rate, Channels);

    private OssPlayback()
    {
        worker = new Thread(Run) { Name = "WindEngine FreeBSD playback", IsBackground = true };
        try { worker.Start(); }
        catch { music.Dispose(); stop.Dispose(); throw; }
    }

    // Open off the game thread. A temporary failure (no device, permissions, or unplug)
    // does not break startup; retry the default device after a delay.
    internal static OssPlayback TryCreate() => new();

    private void Run()
    {
        float[] mix = new float[Frames * Channels];
        short[] pcm = new short[mix.Length];
        while (!stop.IsSet)
        {
            int rate = Rate;
            int fd = OssAudio.TryOpen(false, ref rate, Channels);
            if (fd >= 0)
            {
                try { if (rate == Rate) Play(fd, mix, pcm); }
                finally { OssAudio.close(fd); }
            }
            stop.Wait(2000);
        }
    }

    private void Play(int fd, float[] mix, short[] pcm)
    {
        long deadline = Stopwatch.GetTimestamp();
        long blockTicks = (long)((double)Frames * Stopwatch.Frequency / Rate);
        fixed (short* samples = pcm)
        {
            while (!stop.IsSet)
            {
                Array.Clear(mix);
                MixInto(mix, Frames);
                limiter.ConvertToPcm16(mix, pcm, Frames);
                int offset = 0, bytes = pcm.Length * sizeof(short);
                while (offset < bytes && !stop.IsSet)
                {
                    nint written = OssAudio.write(fd, (byte*)samples + offset, (nuint)(bytes - offset));
                    if (written > 0) offset += (int)written;
                    else if (written < 0 && Marshal.GetLastPInvokeError() is not (OssAudio.Again or OssAudio.Interrupted)) return;
                    else stop.Wait(4);
                }

                long now = Stopwatch.GetTimestamp();
                deadline = Math.Max(now - blockTicks, deadline) + blockTicks;
                if (deadline > now) stop.Wait(Stopwatch.GetElapsedTime(now, deadline));
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Set();
        worker.Join();
        try { music.Dispose(); }
        finally { stop.Dispose(); }
    }
}

internal sealed unsafe class OssMicrophone(int fd, int rate) : IMicrophoneCapture
{
    private int descriptor = fd;
    private int partial = -1;

    internal static bool IsAvailable() => File.Exists(OssAudio.Device);
    internal static Task<IMicrophoneCapture> OpenAsync() => Task.Run<IMicrophoneCapture>(() =>
    {
        int actualRate = 48000;
        int handle = OssAudio.TryOpen(true, ref actualRate, 1);
        return handle < 0 ? throw new IOException("FreeBSD could not open the default OSS capture device.") :
            new OssMicrophone(handle, actualRate);
    });

    public int SampleRate => rate;

    public int Read(Span<short> destination)
    {
        int handle = descriptor;
        ObjectDisposedException.ThrowIf(handle < 0, this);
        if (destination.IsEmpty) return 0;
        Span<byte> bytes = MemoryMarshal.AsBytes(destination);
        int prefix = partial < 0 ? 0 : 1;
        if (prefix != 0) bytes[0] = (byte)partial;
        fixed (byte* output = bytes)
        {
            nint count = OssAudio.read(handle, output + prefix, (nuint)(bytes.Length - prefix));
            if (count <= 0)
            {
                if (count < 0 && Marshal.GetLastPInvokeError() is not (OssAudio.Again or OssAudio.Interrupted))
                    throw new IOException("FreeBSD OSS microphone read failed.");
                return 0;
            }
            int total = (int)count + prefix;
            partial = (total & 1) == 0 ? -1 : bytes[total - 1];
            return total / sizeof(short);
        }
    }

    public void Dispose()
    {
        int handle = Interlocked.Exchange(ref descriptor, -1);
        if (handle >= 0) OssAudio.close(handle);
    }
}
