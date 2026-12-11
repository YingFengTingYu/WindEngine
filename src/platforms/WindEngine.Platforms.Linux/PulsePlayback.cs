using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

/// <summary>Feeds PulseAudio or the default ALSA PCM from a host-owned worker.</summary>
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
        worker = new Thread(() => Run(name)) { Name = "WindEngine Linux playback", IsBackground = true };
        try { worker.Start(); }
        catch { music.Dispose(); stop.Dispose(); throw; }
    }

    public static PulsePlayback TryCreate(string name)
    {
        if (!HasPulseLibrary() && !AlsaPcm.IsAvailable()) return null;
        return new(name);
    }

    internal static bool HasPulseLibrary()
    {
        if (!NativeLibrary.TryLoad(Native.Library, out nint module)) return false;
        NativeLibrary.Free(module);
        return true;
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
        while (!stop.IsSet)
        {
            if (HasPulseLibrary())
            {
                try { Play(name); }
                catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { }
            }
            if (!stop.IsSet)
            {
                try { PlayAlsa(); }
                catch (Exception error) when (error is IOException or DllNotFoundException or EntryPointNotFoundException) { }
            }
            // A missing server or device must not affect window startup. Retry on session changes.
            if (stop.Wait(2000)) break;
        }
    }

    private void PlayAlsa()
    {
        using var alsa = AlsaPcm.TryOpen(capture: false, Rate, Channels);
        if (alsa == null) return;
        long deadline = Stopwatch.GetTimestamp();
        long blockTicks = (long)((double)Frames * Stopwatch.Frequency / Rate);
        while (!stop.IsSet)
        {
            Mix(Frames);
            int sent = 0;
            while (sent < Frames && !stop.IsSet)
            {
                int written = alsa.Write(pcm.AsSpan(sent * Channels), Frames - sent);
                if (written == 0) stop.Wait(4);
                else sent += written;
            }
            long now = Stopwatch.GetTimestamp();
            deadline = Math.Max(now - blockTicks, deadline) + blockTicks;
            if (deadline > now) stop.Wait(Stopwatch.GetElapsedTime(now, deadline));
        }
    }

    private void Play(string name)
    {
        const int ContextReady = 4, StreamReady = 2;
        nint mainloop = Native.pa_mainloop_new();
        if (mainloop == 0) return;
        nint context = 0, stream = 0;
        GCHandle routingHandle = default;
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

            // An explicitly configured sink is not part of the default-device policy.
            DefaultSinkRouting routing = null;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PULSE_SINK")))
            {
                routing = new();
                routingHandle = GCHandle.Alloc(routing);
                routing.Subscribe(context, GCHandle.ToIntPtr(routingHandle));
            }

            while (!stop.IsSet)
            {
                if (Native.pa_mainloop_iterate(mainloop, 0, out _) < 0 ||
                    Native.pa_context_get_state(context) != ContextReady ||
                    Native.pa_stream_get_state(stream) != StreamReady) return;
                routing?.Update(context, stream, GCHandle.ToIntPtr(routingHandle));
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
            if (routingHandle.IsAllocated) routingHandle.Free();
        }
    }

    // Callbacks and Update run on the playback worker's PulseAudio mainloop. Moving the
    // existing sink input keeps its queued PCM and does not reset either engine audio bus.
    private sealed class DefaultSinkRouting
    {
        private const int ServerMask = 0x0080, ServerEvent = 7, FacilityMask = 0x0f;
        private const int RetryDelayMs = 250;
        private bool needsQuery = true, querying, needsMove;
        private string defaultSink, movingTo;
        private long retryQueryAt, retryMoveAt;

        internal void Subscribe(nint context, nint state)
        {
            Native.pa_context_set_subscribe_callback(context, &OnServerChange, state);
            nint operation = Native.pa_context_subscribe(context, ServerMask, 0, 0);
            if (operation != 0) Native.pa_operation_unref(operation);
        }

        internal void Update(nint context, nint stream, nint state)
        {
            long now = Environment.TickCount64;
            if (needsQuery && !querying && now >= retryQueryAt)
            {
                querying = true;
                needsQuery = false;
                nint operation = Native.pa_context_get_server_info(context, &OnServerInfo, state);
                if (operation == 0)
                {
                    querying = false;
                    needsQuery = true;
                    retryQueryAt = now + RetryDelayMs;
                }
                else Native.pa_operation_unref(operation);
            }

            if (querying || needsQuery || !needsMove || movingTo != null || now < retryMoveAt) return;
            needsMove = false;
            if (string.IsNullOrEmpty(defaultSink) ||
                string.Equals(Marshal.PtrToStringUTF8(Native.pa_stream_get_device_name(stream)), defaultSink,
                    StringComparison.Ordinal)) return;

            movingTo = defaultSink;
            nint move = Native.pa_context_move_sink_input_by_name(context, Native.pa_stream_get_index(stream),
                movingTo, &OnMoved, state);
            if (move == 0) FinishMove(false);
            else Native.pa_operation_unref(move);
        }

        private void FinishMove(bool success)
        {
            if (!success && movingTo == defaultSink)
            {
                needsMove = true;
                retryMoveAt = Environment.TickCount64 + RetryDelayMs;
            }
            movingTo = null;
        }

        private static DefaultSinkRouting From(nint state) =>
            (DefaultSinkRouting)GCHandle.FromIntPtr(state).Target;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnServerChange(nint context, int change, uint index, nint state)
        {
            if ((change & FacilityMask) == ServerEvent)
            {
                var routing = From(state);
                routing.needsQuery = true;
                routing.retryQueryAt = 0;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnServerInfo(nint context, ServerInfoPrefix* info, nint state)
        {
            var routing = From(state);
            routing.querying = false;
            if (info == null)
            {
                routing.needsQuery = true;
                routing.retryQueryAt = Environment.TickCount64 + RetryDelayMs;
                return;
            }
            string sink = Marshal.PtrToStringUTF8(info->DefaultSinkName);
            if (sink == routing.defaultSink) return;
            routing.defaultSink = sink;
            routing.needsMove = !string.IsNullOrEmpty(sink);
            routing.retryMoveAt = 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnMoved(nint context, int success, nint state) => From(state).FinishMove(success != 0);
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

    // Prefix of pa_server_info, ending at the only field the router reads.
    [StructLayout(LayoutKind.Sequential)]
    internal struct ServerInfoPrefix
    {
        public nint UserName, HostName, ServerVersion, ServerName;
        public SampleSpec Sample;
        public nint DefaultSinkName;
    }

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

        [DllImport(Library)] internal static extern void pa_context_set_subscribe_callback(nint context,
            delegate* unmanaged[Cdecl]<nint, int, uint, nint, void> callback, nint state);
        [DllImport(Library)] internal static extern nint pa_context_subscribe(nint context, int mask, nint callback, nint state);
        [DllImport(Library)] internal static extern nint pa_context_get_server_info(nint context,
            delegate* unmanaged[Cdecl]<nint, ServerInfoPrefix*, nint, void> callback, nint state);
        [DllImport(Library)] internal static extern nint pa_context_move_sink_input_by_name(nint context, uint stream,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string sink, delegate* unmanaged[Cdecl]<nint, int, nint, void> callback, nint state);
        [DllImport(Library)] internal static extern void pa_operation_unref(nint operation);

        [DllImport(Library)] internal static extern uint pa_stream_get_index(nint stream);
        [DllImport(Library)] internal static extern nint pa_stream_get_device_name(nint stream);
        [DllImport(Library)] internal static extern nint pa_stream_new(nint context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, in SampleSpec spec, nint channelMap);
        [DllImport(Library)] internal static extern int pa_stream_connect_playback(nint stream, nint device, in BufferAttr attr, uint flags, nint volume, nint syncStream);
        [DllImport(Library)] internal static extern int pa_stream_get_state(nint stream);
        [DllImport(Library)] internal static extern nuint pa_stream_writable_size(nint stream);
        [DllImport(Library)] internal static extern int pa_stream_write(nint stream, void* data, nuint bytes, nint freeCallback, long offset, int seek);
        [DllImport(Library)] internal static extern int pa_stream_disconnect(nint stream);
        [DllImport(Library)] internal static extern void pa_stream_unref(nint stream);
    }
}
