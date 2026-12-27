using System.Runtime.InteropServices;
using WindEngine.Audio.Devices;

namespace WindEngine.Platforms.BilibiliToy.Audio;

// The worklet queue contains up to 200 ms of shared music and effects. Schedule
// time-sensitive PCM separately so one stream can stop without flushing its peers.
internal sealed class BrowserPcmOutput(IBrowserBridge bridge, int id) : IScheduledPcmOutput
{
    private const int Rate = BrowserAudioEngine.SampleRate;
    private const int Channels = BrowserAudioEngine.Channels;
    private byte[] buffer = [];
    private float volume = 1;
    private bool running;

    public long? PlayedFrames
    {
        get
        {
            double time = bridge.GetPcmOutputTime(id, volume);
            running = time >= 0;
            return running ? (long)Math.Round(time * Rate) : null;
        }
    }

    public float Volume
    {
        set
        {
            volume = value;
            if (running) _ = bridge.GetPcmOutputTime(id, volume);
        }
    }

    public void Submit(long startFrame, ReadOnlySpan<float> samples)
    {
        var bytes = MemoryMarshal.AsBytes(samples);
        if (buffer.Length < bytes.Length) buffer = new byte[bytes.Length];
        bytes.CopyTo(buffer);
        bridge.SchedulePcm(id, (double)startFrame / Rate, buffer, samples.Length / Channels);
    }

    public void Reset()
    {
        running = false;
        bridge.StopPcmOutput(id);
    }

    public void Dispose() => Reset();
}
