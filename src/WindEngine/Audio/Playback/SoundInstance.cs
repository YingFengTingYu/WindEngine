#nullable enable annotations
using WindEngine.Audio.Decoding;

namespace WindEngine.Audio.Playback;

/// <summary>A handle always identifies one sound, even when its playback channel is reused.</summary>
public sealed class SoundInstance : IDisposable
{
    private enum State { Ready, Playing, Paused, Stopped, Released }
    private readonly object playback = new();
    private readonly double sourceFramesPerOutputFrame;
    private SoundClip clip;
    private State state;
    private bool looping;
    private double position;
    private float basePan;
    private float baseVolume = 1;
    private float pan;
    private float volume = 1;
    private float pitch = 1;
    private SpatialMix? spatial;
    internal volatile int Slot = -1;
    internal bool AutoRelease { get; private set; }
    /// <summary>When a reusable instance starts with no free channel, it can replace a strictly
    /// lower priority auto-releasing instance. Equal priorities preserve the existing voice.</summary>
    public int Priority { get; set; }

    internal SoundInstance(SoundClip clip, int outputRate)
    {
        this.clip = clip;
        sourceFramesPerOutputFrame = clip.Buffer.Format.SampleRate / (double)outputRate;
    }

    public bool IsPaused { get { lock (playback) return state == State.Paused; } }
    public bool IsPlaying() { lock (playback) return state == State.Playing; }
    public bool IsDormant() { lock (playback) return state == State.Stopped; }
    public bool IsReleased() { lock (playback) return Released; }
    private bool Released => state == State.Released || (state == State.Stopped && AutoRelease);

    public void Pause() { lock (playback) if (state == State.Playing) state = State.Paused; }
    public void Resume() { lock (playback) if (state == State.Paused) state = State.Playing; }
    public void Release() => Volatile.Read(ref clip)?.Mixer.Stop(this, release: true);
    public void Dispose() => Release();
    public void Stop() => Volatile.Read(ref clip)?.Mixer.Stop(this, release: false);

    /// <summary>Restart from frame zero. Auto-release is final on completion.
    /// An explicit Stop before completion cancels it and keeps the instance.</summary>
    public bool Play(bool looping, bool autoRelease = false) =>
        Volatile.Read(ref clip)?.Mixer.Play(this, looping, autoRelease) == true;

    internal bool Start(bool loop, bool autoRelease)
    {
        lock (playback)
        {
            if (Released) return false;
            looping = loop;
            AutoRelease = autoRelease;
            position = 0;
            state = State.Playing;
            return true;
        }
    }

    internal void Detach(bool release, bool stop)
    {
        lock (playback)
        {
            Slot = -1;
            if (clip == null) return;
            if (release || Released)
            {
                state = State.Released;
                clip.Instances.Remove(this);
                Volatile.Write(ref clip, null);
            }
            else if (stop)
            {
                position = 0;
                AutoRelease = false;
                state = State.Stopped;
            }
        }
    }

    public void SetBaseVolume(double value) { lock (playback) baseVolume = double.IsFinite(value) ? (float)Math.Clamp(value, 0, 1) : 0; }
    public void SetBasePan(int value) { lock (playback) basePan = Math.Clamp(value / 100f, -1, 1); }
    public void SetPan(int position) { lock (playback) pan = Math.Clamp(position / 10000f, -1, 1); }
    public double GetVolume() { lock (playback) return Released ? 0 : volume; }

    public void SetVolume(double volume)
    {
        // Game-side attenuation compensation may legitimately exceed one.
        lock (playback) this.volume = float.IsFinite((float)volume) ? (float)Math.Max(volume, 0) : 0;
    }

    public void AdjustPitch(double semitoneSteps)
    {
        lock (playback)
            if (!Released) pitch = SoundPitch.GetPlaybackRate(semitoneSteps, clip.Buffer.SourceSampleRate);
    }

    public void Apply3D(in AudioListener listener, in AudioEmitter emitter)
    {
        lock (playback)
        {
            if (Released) return;
            if (clip.Buffer.Format.ChannelCount != 1)
                throw new InvalidOperationException("A point sound requires a mono clip.");
            spatial = SpatialMix.Calculate(listener, emitter);
        }
    }

    public void Clear3D() { lock (playback) spatial = null; }

    /// <summary>Byte offset in decoded PCM16, aligned to a complete frame.</summary>
    public int GetSoundPosition()
    {
        lock (playback)
        {
            if (clip == null) return 0;
            var buffer = clip.Buffer;
            double frame = looping ? position % buffer.FrameCount : Math.Min(position, buffer.FrameCount);
            return checked((int)frame * buffer.Format.ChannelCount * sizeof(short));
        }
    }

    public void SetSoundPosition(int position)
    {
        lock (playback)
        {
            if (Released) return;
            var buffer = clip.Buffer;
            this.position = Math.Clamp(position / (buffer.Format.ChannelCount * sizeof(short)), 0, buffer.FrameCount);
        }
    }

    internal void Mix(int slot, float[] destination, int frames, float masterGain)
    {
        if (!Monitor.TryEnter(playback)) return;
        try
        {
            if (Slot != slot || state != State.Playing || frames == 0) return;
            var buffer = clip.Buffer;
            MixPcm(buffer, destination, frames, masterGain);
            if (position < buffer.FrameCount) return;
            if (looping) position %= buffer.FrameCount;
            else state = State.Stopped;
        }
        finally { Monitor.Exit(playback); }
    }

    private void MixPcm(Pcm16SoundBuffer buffer, float[] destination, int frameCount, float masterGain)
    {
        float gain = baseVolume * volume * masterGain * (spatial?.Gain ?? 1f);
        float combinedPan = Math.Clamp(basePan + pan + (spatial?.Pan ?? 0f), -1f, 1f);
        float leftScale = gain * (combinedPan <= 0f ? 1f : 1f - combinedPan) / 32768f;
        float rightScale = gain * (combinedPan >= 0f ? 1f : 1f + combinedPan) / 32768f;
        ReadOnlySpan<short> samples = buffer.Samples;
        int sourceFrames = buffer.FrameCount;
        int channelCount = buffer.Format.ChannelCount;
        int rightChannel = channelCount - 1;
        double step = sourceFramesPerOutputFrame * pitch * (spatial?.Rate ?? 1f);
        bool audible = gain > 0f;
        if (step == 1.0 && position == Math.Truncate(position))
        {
            MixAtNormalPitch(destination, frameCount, samples, sourceFrames, channelCount, leftScale, rightScale, audible);
            return;
        }

        for (int frame = 0; frame < frameCount; frame++)
        {
            if (position >= sourceFrames)
            {
                if (looping)
                {
                    position %= sourceFrames;
                }
                else
                {
                    break;
                }
            }

            if (audible)
            {
                int sourceFrame = Math.Min(sourceFrames - 1, (int)position);
                int nextFrame = looping && sourceFrame == sourceFrames - 1 ? 0 : Math.Min(sourceFrames - 1, sourceFrame + 1);
                float fraction = (float)(position - sourceFrame);
                int destinationIndex = frame * 2;
                int sourceIndex = sourceFrame * channelCount;
                int nextIndex = nextFrame * channelCount;
                float leftSample = BclCompat.ReadAt(samples,sourceIndex) + (BclCompat.ReadAt(samples,nextIndex) - BclCompat.ReadAt(samples,sourceIndex)) * fraction;
                float rightSample = rightChannel == 0 ? leftSample : BclCompat.ReadAt(samples,sourceIndex + rightChannel) + (BclCompat.ReadAt(samples,nextIndex + rightChannel) - BclCompat.ReadAt(samples,sourceIndex + rightChannel)) * fraction;
                destination[destinationIndex] += leftSample * leftScale;
                destination[destinationIndex + 1] += rightSample * rightScale;
            }

            position += step;
        }
    }

    private void MixAtNormalPitch(float[] destination, int frameCount, ReadOnlySpan<short> samples, int sourceFrames, int channelCount, float leftScale, float rightScale, bool audible)
    {
        int sourceFrame = (int)position;
        int destinationFrame = 0;
        while (destinationFrame < frameCount)
        {
            if (sourceFrame >= sourceFrames)
            {
                if (!looping)
                {
                    break;
                }

                sourceFrame %= sourceFrames;
            }

            int chunkFrames = Math.Min(frameCount - destinationFrame, sourceFrames - sourceFrame);
            if (audible)
            {
                int sourceIndex = sourceFrame * channelCount;
                int destinationIndex = destinationFrame * 2;
                int rightChannel = channelCount - 1;
                int sourceEnd = sourceIndex + chunkFrames * channelCount;
                while (sourceIndex < sourceEnd)
                {
                    destination[destinationIndex] += BclCompat.ReadAt(samples,sourceIndex) * leftScale;
                    destination[destinationIndex + 1] += BclCompat.ReadAt(samples,sourceIndex + rightChannel) * rightScale;
                    sourceIndex += channelCount;
                    destinationIndex += 2;
                }
            }

            sourceFrame += chunkFrames;
            destinationFrame += chunkFrames;
        }

        position = sourceFrame;
    }
}
