using System.Diagnostics;
using System.Runtime.InteropServices;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.NetBSD.Audio;

/// <summary>NetBSD kernel audio(4) through /dev/audio and libc; no user-space audio library.</summary>
internal static unsafe class NetBsdAudio
{
    internal const string Device = "/dev/audio";
    internal const int Again = 35, Interrupted = 4;
    private const int NonBlocking = 0x04, CloseOnExec = 0x00400000;
    private const int Signed16LE = 6, Signed16BE = 7;
    private const string Libc = NetBSDInterop.LibC;

    [StructLayout(LayoutKind.Sequential)]
    internal struct ChannelInfo
    {
        internal uint SampleRate, Channels, Precision, Encoding;
        private fixed uint Remaining[8];
        internal byte Pause;
        private fixed byte Unchanged[7];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AudioInfo
    {
        internal ChannelInfo Play, Record;
        private fixed uint Unchanged[5];
        internal uint Mode;
    }

    // NetBSD sys/audioio.h and sys/ioccom.h: AUDIO_SETINFO = _IOWR('A', 22, audio_info_t).
    internal static nuint SetInfoRequest => 0xc0004116u | ((nuint)sizeof(AudioInfo) << 16);

    internal static int TryOpen(bool capture, ref int rate, int channels)
    {
        int fd = open(Device, NonBlocking | CloseOnExec | (capture ? 0 : 1));
        if (fd < 0) return -1;
        AudioInfo info;
        byte* data = (byte*)&info;
        for (int i = 0; i < sizeof(AudioInfo); i++) data[i] = 0xff; // AUDIO_INITINFO.
        ChannelInfo* format = capture ? &info.Record : &info.Play;
        uint encoding = (uint)(BitConverter.IsLittleEndian ? Signed16LE : Signed16BE);
        format->SampleRate = (uint)rate;
        format->Channels = (uint)channels;
        format->Precision = 16;
        format->Encoding = encoding;
        format->Pause = 0;
        info.Mode = capture ? 2u : 1u;
        if (ioctl(fd, SetInfoRequest, &info) == 0 &&
            format->SampleRate > 0 && format->SampleRate <= int.MaxValue &&
            format->Channels == (uint)channels && format->Precision == 16 &&
            format->Encoding == encoding)
        {
            rate = (int)format->SampleRate;
            return fd;
        }
        close(fd);
        return -1;
    }

    [DllImport(Libc, SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport(Libc, SetLastError = true)] private static extern int ioctl(int fd, nuint request, void* argument);
    [DllImport(Libc)] internal static extern int close(int fd);
    [DllImport(Libc, SetLastError = true)] internal static extern nint read(int fd, void* output, nuint size);
    [DllImport(Libc, SetLastError = true)] internal static extern nint write(int fd, void* input, nuint size);
}

internal sealed unsafe class NetBsdPlayback : BufferedAudioDevice, IDisposable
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

    private NetBsdPlayback()
    {
        worker = new Thread(Run) { Name = "WindEngine NetBSD playback", IsBackground = true };
        try { worker.Start(); }
        catch { music.Dispose(); stop.Dispose(); throw; }
    }

    // Open off the game thread. A temporary failure (no device, permissions, or unplug)
    // does not break startup; retry the default device after a delay.
    internal static NetBsdPlayback TryCreate() => new();

    private void Run()
    {
        float[] mix = new float[Frames * Channels];
        short[] pcm = new short[mix.Length];
        while (!stop.IsSet)
        {
            int rate = Rate;
            int fd = NetBsdAudio.TryOpen(false, ref rate, Channels);
            if (fd >= 0)
            {
                try { if (rate == Rate) Play(fd, mix, pcm); }
                finally { NetBsdAudio.close(fd); }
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
                BclCompat.Clear(mix);
                MixInto(mix, Frames);
                limiter.ConvertToPcm16(mix, pcm, Frames);
                int offset = 0, bytes = pcm.Length * sizeof(short);
                while (offset < bytes && !stop.IsSet)
                {
                    nint written = NetBsdAudio.write(fd, (byte*)samples + offset, (nuint)(bytes - offset));
                    if (written > 0) offset += (int)written;
                    else if (written < 0 && NetBSDInterop.LastError() is not (NetBsdAudio.Again or NetBsdAudio.Interrupted)) return;
                    else stop.Wait(4);
                }

                long now = Stopwatch.GetTimestamp();
                deadline = Math.Max(now - blockTicks, deadline) + blockTicks;
                if (deadline > now) stop.Wait(BclCompat.GetElapsedTime(now, deadline));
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

internal sealed unsafe class NetBsdMicrophone(int fd, int rate) : IMicrophoneCapture
{
    private int descriptor = fd;
    private int partial = -1;

    internal static bool IsAvailable() => File.Exists(NetBsdAudio.Device);
    internal static Task<IMicrophoneCapture> OpenAsync() => Task.Run<IMicrophoneCapture>(() =>
    {
        int actualRate = 48000;
        int handle = NetBsdAudio.TryOpen(true, ref actualRate, 1);
        return handle < 0 ? throw new IOException("NetBSD could not open the default audio(4) capture device.") :
            new NetBsdMicrophone(handle, actualRate);
    });

    public int SampleRate => rate;

    public int Read(Span<short> destination)
    {
        int handle = descriptor;
        BclCompat.ThrowIfDisposed(handle < 0, this);
        if (destination.IsEmpty) return 0;
        Span<byte> bytes = MemoryMarshal.AsBytes(destination);
        int prefix = partial < 0 ? 0 : 1;
        if (prefix != 0) bytes[0] = (byte)partial;
        fixed (byte* output = bytes)
        {
            nint count = NetBsdAudio.read(handle, output + prefix, (nuint)(bytes.Length - prefix));
            if (count <= 0)
            {
                if (count < 0 && NetBSDInterop.LastError() is not (NetBsdAudio.Again or NetBsdAudio.Interrupted))
                    throw new IOException("NetBSD audio(4) microphone read failed.");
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
        if (handle >= 0) NetBsdAudio.close(handle);
    }
}
