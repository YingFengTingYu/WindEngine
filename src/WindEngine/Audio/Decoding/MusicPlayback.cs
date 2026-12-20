#nullable enable annotations
using WindEngine.Audio.Devices;

namespace WindEngine.Audio.Decoding;

/// <summary>One decoder cursor. The device serializes transport changes with mixing.</summary>
public abstract class MusicPlayback : IPcmSource, IDisposable
{
    public const int StereoChannels = 2;
    private enum State { Stopped, Playing, Paused }
    private volatile State state;
    private readonly Func<double> masterVolume;
    private double fadeStep;
    private double volumeCap = 1;
    private double volume;
    private bool stopOnFade;

    protected MusicPlayback(Func<double> masterVolume, int outputSampleRate)
    {
        BclCompat.ThrowIfNegativeOrZero(outputSampleRate);
        this.masterVolume = masterVolume ?? throw new ArgumentNullException(nameof(masterVolume));
        OutputSampleRate = outputSampleRate;
    }

    protected int OutputSampleRate { get; }
    public bool IsPlaying => state != State.Stopped;
    public bool IsPaused => state == State.Paused;
    public bool Loop { get; private set; }
    public bool IsActive => state == State.Playing;

    public void Play(bool loop = true) => Start(0, loop);

    protected void Start(int order, bool loop)
    {
        Loop = loop;
        SeekForPlay(order);
        SetVolume(volumeCap);
        state = State.Playing;
    }

    public void Stop()
    {
        state = State.Stopped;
        SetVolume(0);
    }

    public void Pause() { if (IsPlaying) state = State.Paused; }
    public void Resume() { if (IsPaused) state = State.Playing; }

    private static double Normalize(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;

    public void SetVolume(double value)
    {
        volume = Math.Min(Normalize(value), volumeCap);
        fadeStep = 0;
    }

    public void SetMaxVolume(double value)
    {
        volumeCap = Normalize(value);
        volume = Math.Min(volume, volumeCap);
    }

    internal void Fade(double step, bool stop)
    {
        fadeStep = step;
        stopOnFade = stop;
    }

    internal void UpdateFade()
    {
        if (fadeStep == 0 || !IsActive) return;
        volume += fadeStep;
        if (fadeStep > 0 && volume >= volumeCap) SetVolume(volumeCap);
        else if (volume <= 0)
        {
            SetVolume(0);
            if (stopOnFade) Stop();
        }
    }

    protected float CurrentGain() => (float)(volume * Normalize(masterVolume()));
    protected abstract void SeekForPlay(int order);
    public abstract double GetPositionSeconds();
    public abstract double GetDurationSeconds();
    public abstract bool SetPositionSeconds(double seconds);
    public abstract void MixInto(float[] destination, int frameCount);
    public abstract void Dispose();
}

/// <summary>Creates an independent stopped cursor over shared, immutable decoded data.
/// Called outside the audio lock. The new cursor must survive disposal of the original track and payload.</summary>
public interface IMusicLayerSource
{
    MusicPlayback CreateLayer(Func<double> masterVolume, int sampleRate);
}

/// <summary>Optional pattern controls implemented by tracker decoders only.</summary>
public interface ITrackerPlayback
{
    (int Order, int Row)? TrackerPosition { get; }
    void PlayFromOrder(int order, bool loop);
    int GetMusicBpm();
    void SetMusicBpm(int bpm);
    int GetMusicSpeed();
    void SetMusicSpeed(int speed);
    void SetTrackVolume(int track, float volume);
    void SetOrderPosition(int order);
    void SetAmplify(double amp);
}
