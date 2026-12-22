using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;

namespace WindEngine.Audio.Mixing;

// Control changes take gate then the individual voice lock. The output callback
// never takes gate, waits for another thread, or visits unassigned handles.
internal sealed class SoundMixer(IAudioDevice device, int capacity) : IPcmSource, IDisposable
{
    private readonly object gate = new();
    private readonly HashSet<SoundClip> clips = [];
    private readonly SoundInstance[] slots = new SoundInstance[capacity];
    private int occupied;
    private bool registered;
    private bool disposed;
    private bool active = true;
    private double volume = 1;
    public bool IsActive => Volatile.Read(ref occupied) != 0;
    internal int Occupied => Volatile.Read(ref occupied);

    internal double Volume
    {
        get => Volatile.Read(ref volume);
        set => Volatile.Write(ref volume, double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0);
    }

    internal SoundClip Load(Pcm16SoundBuffer buffer)
    {
        lock (gate)
        {
            BclCompat.ThrowIfDisposed(disposed, this);
            var clip = new SoundClip(this, buffer);
            clips.Add(clip);
            return clip;
        }
    }

    internal SoundInstance Create(SoundClip clip, bool reserve)
    {
        lock (gate)
        {
            BclCompat.ThrowIfDisposed(!clips.Contains(clip), clip);
            int slot = reserve ? FindSlot() : -1;
            if (reserve && slot < 0) return null;
            if (!registered)
            {
                try { device.RegisterSource(this, AudioBus.Direct); }
                catch (Exception error)
                {
                    throw DisposalBatch.Preserve(error, () => device.UnregisterSource(this, AudioBus.Direct));
                }
                registered = true;
            }
            var instance = new SoundInstance(clip, device.MixFormat.SampleRate);
            clip.Instances.Add(instance);
            if (reserve) Attach(instance, slot);
            return instance;
        }
    }

    private int FindSlot()
    {
        if (occupied == slots.Length) ReclaimFinished();
        return Array.IndexOf(slots, null);
    }

    private void Attach(SoundInstance sound, int slot)
    {
        sound.Slot = slot;
        Volatile.Write(ref slots[slot], sound);
        Volatile.Write(ref occupied, occupied + 1);
    }

    internal bool Play(SoundInstance sound, bool looping, bool autoRelease)
    {
        lock (gate)
        {
            if (!active || sound.IsReleased()) return false;
            if (sound.Slot < 0)
            {
                int slot = FindSlot();
                if (slot < 0)
                {
                    int lowest = sound.Priority;
                    foreach (var candidate in slots)
                    {
                        if (candidate == null || !candidate.AutoRelease || candidate.Priority >= lowest) continue;
                        lowest = candidate.Priority;
                        slot = candidate.Slot;
                    }
                    if (slot < 0) return false;
                    Detach(slots[slot], true, stop: true);
                }
                Attach(sound, slot);
            }
            return sound.Start(looping, autoRelease);
        }
    }

    internal void Stop(SoundInstance sound, bool release)
    {
        lock (gate) Detach(sound, release, stop: true);
    }

    private void Detach(SoundInstance sound, bool release, bool stop)
    {
        int slot = sound.Slot;
        if (slot >= 0)
        {
            Volatile.Write(ref slots[slot], null);
            Volatile.Write(ref occupied, occupied - 1);
        }
        sound.Detach(release, stop);
    }

    internal void ReclaimFinished()
    {
        if (!IsActive) return;
        lock (gate)
        {
            foreach (var sound in slots)
                if (sound != null && sound.IsDormant()) Detach(sound, false, stop: false);
        }
    }

    internal void SetActive(bool value)
    {
        lock (gate)
        {
            active = value;
            if (active) return;
            foreach (var sound in slots)
                if (sound != null) Detach(sound, sound.AutoRelease, stop: true);
        }
    }

    internal void Unload(SoundClip clip)
    {
        lock (gate)
        {
            if (!clips.Remove(clip)) return;
            // Detach removes its own handle. HashSet permits removal during enumeration.
            foreach (var sound in clip.Instances) Detach(sound, true, stop: true);
            clip.ReleaseBuffer();
            if (registered && clips.Count == 0)
            {
                registered = false;
                device.UnregisterSource(this, AudioBus.Direct);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            foreach (var clip in clips) Unload(clip);
        }
    }

    public void MixInto(float[] destination, int frameCount)
    {
        if ((uint)frameCount > (uint)(destination.Length / 2))
            throw new ArgumentOutOfRangeException(nameof(frameCount));
        if (!IsActive) return;
        // Leave the historical 35% headroom for overlapping effects only at mix time.
        float gain = (float)(Volume * 0.65);
        for (int i = 0; i < slots.Length; i++)
            Volatile.Read(ref slots[i])?.Mix(i, destination, frameCount, gain);
    }
}
