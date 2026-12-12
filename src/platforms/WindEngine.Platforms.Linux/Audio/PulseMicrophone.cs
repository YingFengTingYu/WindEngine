using WindEngine.Audio.Devices;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static WindEngine.Platforms.Linux.Audio.PulsePlayback;

namespace WindEngine.Platforms.Linux.Audio;

/// <summary>Optional live mono PulseAudio or ALSA capture, opened only at the game's request.</summary>
internal sealed class PulseMicrophone : IMicrophoneCapture
{
    private const int Rate = 48000;
    private readonly MicrophoneBuffer samples = new(Rate);
    private readonly ManualResetEventSlim stop = new();
    private readonly TaskCompletionSource<IMicrophoneCapture> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread worker;
    private Exception failure;
    private int disposed;

    private PulseMicrophone(string name)
    {
        worker = new(() => Capture(name)) { Name = "WindEngine Linux microphone", IsBackground = true };
        try { worker.Start(); }
        catch { stop.Dispose(); throw; }
    }

    internal static bool IsAvailable() => HasPulseLibrary() || AlsaPcm.IsAvailable();

    internal static async Task<IMicrophoneCapture> OpenAsync(string name)
    {
        var microphone = new PulseMicrophone(name);
        try { return await microphone.ready.Task.ConfigureAwait(false); }
        catch { microphone.Dispose(); throw; }
    }

    public int SampleRate => Rate;

    public int Read(Span<short> destination)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Volatile.Read(ref failure) is { } error) throw new IOException("Linux microphone input stopped.", error);
        return samples.Read(destination);
    }

    private void Capture(string name)
    {
        try
        {
            Exception pulseStartupFailure = null;
            if (HasPulseLibrary())
            {
                try { Run(name); return; }
                catch (Exception error) when (!ready.Task.IsCompleted &&
                    error is IOException or DllNotFoundException or EntryPointNotFoundException)
                {
                    pulseStartupFailure = error;
                }
            }
            using var alsa = AlsaPcm.TryOpen(capture: true, Rate, 1);
            if (alsa == null) throw new IOException("No Linux capture endpoint could be opened.", pulseStartupFailure);
            ready.TrySetResult(this);
            Span<short> block = stackalloc short[512];
            while (!stop.IsSet)
            {
                int count = alsa.Read(block);
                if (count != 0) samples.Write(block[..count]);
                // Keep regular capture cadence even if a virtual PCM always reports ready.
                stop.Wait(count == 0 ? 4 : Math.Max(1, count * 1000 / Rate));
            }
        }
        catch (Exception error)
        {
            if (!ready.TrySetException(error)) Volatile.Write(ref failure, error);
        }
    }

    private unsafe void Run(string name)
    {
        nint loop = Native.pa_mainloop_new();
        if (loop == 0) throw new IOException("Could not create a PulseAudio input loop.");
        nint context = 0, stream = 0;
        try
        {
            context = Native.pa_context_new(Native.pa_mainloop_get_api(loop), name);
            if (context == 0 || Native.pa_context_connect(context, 0, 1, 0) < 0 || !AwaitReady(loop, context, 0))
                throw new IOException("Could not connect to the desktop audio server for recording.");
            SampleSpec spec = new(BitConverter.IsLittleEndian ? 3 : 4, Rate, 1);
            stream = Native.pa_stream_new(context, "Microphone", in spec, 0);
            BufferAttr buffer = new(Rate * 2, uint.MaxValue, uint.MaxValue, uint.MaxValue, 960 * 2);
            if (stream == 0 || Record.pa_stream_connect_record(stream, 0, in buffer, 0x2000) < 0 ||
                !AwaitReady(loop, context, stream))
                throw new IOException("Could not open the desktop's default recording source.");
            ready.TrySetResult(this);

            Span<short> silence = stackalloc short[512];
            silence.Clear();
            while (!stop.IsSet)
            {
                if (Native.pa_mainloop_iterate(loop, 0, out _) < 0 || Native.pa_context_get_state(context) != 4 ||
                    Native.pa_stream_get_state(stream) != 2)
                    throw new IOException("The PulseAudio recording stream disconnected.");
                for (int block = 0; block < 16 && !stop.IsSet; block++)
                {
                    if (Record.pa_stream_peek(stream, out short* audio, out nuint bytes) < 0)
                        throw new IOException("Could not read the PulseAudio recording stream.");
                    if (bytes == 0) break;
                    try
                    {
                        int count = (int)Math.Min(bytes / 2, (nuint)Rate);
                        if (audio != null)
                        {
                            // Use the last second if an unusually large fragment arrives.
                            samples.Write(new ReadOnlySpan<short>(audio + (nint)(bytes / 2 - (nuint)count), count));
                        }
                        else for (; count > 0; count -= silence.Length)
                            samples.Write(silence[..Math.Min(count, silence.Length)]);
                    }
                    finally { Record.pa_stream_drop(stream); }
                }
                stop.Wait(4);
            }
        }
        finally
        {
            if (stream != 0) { Native.pa_stream_disconnect(stream); Native.pa_stream_unref(stream); }
            if (context != 0) { Native.pa_context_disconnect(context); Native.pa_context_unref(context); }
            Native.pa_mainloop_free(loop);
        }
    }

    private bool AwaitReady(nint loop, nint context, nint stream)
    {
        long start = Stopwatch.GetTimestamp();
        while (!stop.IsSet && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(3))
        {
            if (Native.pa_mainloop_iterate(loop, 0, out _) < 0) return false;
            int cs = Native.pa_context_get_state(context);
            if (cs >= 5) return false;
            if (stream == 0 && cs == 4) return true;
            if (stream != 0)
            {
                int state = Native.pa_stream_get_state(stream);
                if (state >= 3) return false;
                if (state == 2) return true;
            }
            stop.Wait(4);
        }
        return false;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Set();
        worker.Join();
        stop.Dispose();
    }

    private static unsafe class Record
    {
        [DllImport(Native.Library)] internal static extern int pa_stream_connect_record(nint stream, nint device, in BufferAttr attr, uint flags);
        [DllImport(Native.Library)] internal static extern int pa_stream_peek(nint stream, out short* data, out nuint bytes);
        [DllImport(Native.Library)] internal static extern int pa_stream_drop(nint stream);
    }
}
