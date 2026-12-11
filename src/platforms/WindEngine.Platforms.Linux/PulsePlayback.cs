using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

/// <summary>Feeds the session's PulseAudio-compatible server from a host-owned worker.</summary>
internal sealed unsafe class PulsePlayback : IAudioDevice, IDisposable
{
    private const int Rate = 44100, Channels = 2, Frames = 512, BytesPerFrame = Channels * sizeof(short);
    private readonly PcmSourceSet sounds = new();
    private readonly BufferedPcmBus music = new(new AudioFormat(Rate, Channels), Frames, Rate / 8, Rate / 4 + Frames, useBackgroundThread: true);
    private readonly AudioOutputLimiter limiter = new(Rate);
    private readonly float[] mix = new float[Frames * Channels];
    private readonly short[] pcm = new short[Frames * Channels];
    private readonly ManualResetEventSlim stop = new();
    private readonly Thread worker;
    private int disposed;

    private PulsePlayback(string name)
    {
        worker = new Thread(() => Run(name)) { Name = "WindEngine PulseAudio playback", IsBackground = true };
        try { worker.Start(); }
        catch { music.Dispose(); stop.Dispose(); throw; }
    }

    public static PulsePlayback TryCreate(string name)
    {
        if (!NativeLibrary.TryLoad(Native.Library, out nint module)) return null;
        NativeLibrary.Free(module);
        return new(name);
    }

    public AudioFormat MixFormat => new(Rate, Channels);
    public void RegisterSource(IPcmSource source, AudioBus bus)
    {
        if (bus == AudioBus.Music) music.RegisterSource(source);
        else sounds.Add(source);
    }
    public void UnregisterSource(IPcmSource source, AudioBus bus)
    {
        if (bus == AudioBus.Music) music.UnregisterSource(source);
        else sounds.Remove(source);
    }
    public void WithAudioLock(AudioBus bus, Action action)
    {
        if (bus == AudioBus.Music) music.WithLock(action);
        else sounds.WithLock(action);
    }
    public bool TryWithAudioLock(AudioBus bus, Action action) =>
        bus == AudioBus.Music ? music.TryWithLock(action) : sounds.TryWithLock(action);
    public void DiscardBufferedAudio(AudioBus bus)
    {
        if (bus == AudioBus.Music) music.Discard();
    }
    public void PumpAudio() => music.Pump();
    public void FlushAudio() { } // Do not block the update thread on the sound server.

    private void Run(string name)
    {
        try
        {
            while (!stop.IsSet)
            {
                Play(name);
                // A missing server or device must not affect window startup. Retry on session changes.
                if (stop.Wait(2000)) break;
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    private void Play(string name)
    {
        const int ContextReady = 4, StreamReady = 2;
        nint mainloop = Native.pa_mainloop_new();
        if (mainloop == 0) return;
        nint context = 0, stream = 0;
        try
        {
            context = Native.pa_context_new(Native.pa_mainloop_get_api(mainloop), name);
            if (context == 0 || Native.pa_context_connect(context, 0, 1, 0) < 0) return; // NOAUTOSPAWN
            if (!WaitUntilReady(mainloop, context, stream: 0)) return;

            SampleSpec sample = new(BitConverter.IsLittleEndian ? 3 : 4, Rate, Channels); // S16LE/BE
            stream = Native.pa_stream_new(context, "Game audio", in sample, 0);
            if (stream == 0) return;
            BufferAttr attr = new(uint.MaxValue, Frames * 8 * BytesPerFrame, uint.MaxValue,
                Frames * BytesPerFrame, uint.MaxValue);
            if (Native.pa_stream_connect_playback(stream, 0, in attr, 0x2000, 0, 0) < 0 || // ADJUST_LATENCY
                !WaitUntilReady(mainloop, context, stream)) return;

            while (!stop.IsSet)
            {
                if (Native.pa_mainloop_iterate(mainloop, 0, out _) < 0 ||
                    Native.pa_context_get_state(context) != ContextReady ||
                    Native.pa_stream_get_state(stream) != StreamReady) return;
                nuint available = Native.pa_stream_writable_size(stream);
                if (available == nuint.MaxValue) return;
                // Bound each pass even when a server asks for a large initial buffer.
                for (int writes = 0; writes < 8 && available >= BytesPerFrame && !stop.IsSet; writes++)
                {
                    int frames = (int)Math.Min((nuint)Frames, available / BytesPerFrame);
                    Mix(frames);
                    nuint bytes = (nuint)(frames * BytesPerFrame);
                    fixed (short* samples = pcm)
                        if (Native.pa_stream_write(stream, samples, bytes, 0, 0, 0) < 0) return;
                    available -= bytes;
                }
                stop.Wait(4);
            }
        }
        finally
        {
            if (stream != 0)
            {
                Native.pa_stream_disconnect(stream);
                Native.pa_stream_unref(stream);
            }
            if (context != 0)
            {
                Native.pa_context_disconnect(context);
                Native.pa_context_unref(context);
            }
            Native.pa_mainloop_free(mainloop);
        }
    }

    private bool WaitUntilReady(nint mainloop, nint context, nint stream)
    {
        long start = Stopwatch.GetTimestamp();
        while (!stop.IsSet && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(3))
        {
            if (Native.pa_mainloop_iterate(mainloop, 0, out _) < 0) return false;
            int state = Native.pa_context_get_state(context);
            if (state >= 5) return false;
            if (stream == 0 && state == 4) return true;
            if (stream != 0)
            {
                state = Native.pa_stream_get_state(stream);
                if (state >= 3) return false;
                if (state == 2) return true;
            }
            stop.Wait(4);
        }
        return false;
    }

    private void Mix(int frames)
    {
        Array.Clear(mix, 0, frames * Channels);
        music.MixInto(mix, frames);
        foreach (IPcmSource source in sounds.Snapshot) source.MixInto(mix, frames);
        limiter.ConvertToPcm16(mix.AsSpan(0, frames * Channels), pcm.AsSpan(0, frames * Channels), frames);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Set();
        worker.Join();
        try { music.Dispose(); }
        finally { stop.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct SampleSpec(int Format, uint Rate, byte Channels);
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct BufferAttr(uint MaxLength, uint TargetLength, uint Prebuffer, uint MinimumRequest, uint FragmentSize);

    internal static class Native
    {
        internal const string Library = "libpulse.so.0";
        [DllImport(Library)] internal static extern nint pa_mainloop_new();
        [DllImport(Library)] internal static extern nint pa_mainloop_get_api(nint loop);
        [DllImport(Library)] internal static extern int pa_mainloop_iterate(nint loop, int block, out int result);
        [DllImport(Library)] internal static extern void pa_mainloop_free(nint loop);

        [DllImport(Library)] internal static extern nint pa_context_new(nint api, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(Library)] internal static extern int pa_context_connect(nint context, nint server, int flags, nint spawn);
        [DllImport(Library)] internal static extern int pa_context_get_state(nint context);
        [DllImport(Library)] internal static extern void pa_context_disconnect(nint context);
        [DllImport(Library)] internal static extern void pa_context_unref(nint context);

        [DllImport(Library)] internal static extern nint pa_stream_new(nint context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, in SampleSpec spec, nint channelMap);
        [DllImport(Library)] internal static extern int pa_stream_connect_playback(nint stream, nint device, in BufferAttr attr, uint flags, nint volume, nint syncStream);
        [DllImport(Library)] internal static extern int pa_stream_get_state(nint stream);
        [DllImport(Library)] internal static extern nuint pa_stream_writable_size(nint stream);
        [DllImport(Library)] internal static extern int pa_stream_write(nint stream, void* data, nuint bytes, nint freeCallback, long offset, int seek);
        [DllImport(Library)] internal static extern int pa_stream_disconnect(nint stream);
        [DllImport(Library)] internal static extern void pa_stream_unref(nint stream);
    }
}
