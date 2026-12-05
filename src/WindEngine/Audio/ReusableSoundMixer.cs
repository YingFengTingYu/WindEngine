using System.Threading;

namespace WindEngine;

// The device registers one source when the first handle is prepared. Only the fixed
// playback slots are visited by the realtime callback. The control thread owns the registry.
internal sealed class ReusableSoundMixer(IAudioDevice device, int capacity) : IPcmSource
{
    private readonly ReusableSoundInstance[] slots = new ReusableSoundInstance[capacity];
    private readonly HashSet<ReusableSoundInstance> prepared = [];
    private readonly object gate = new();
    private int reservedLegacy;
    private volatile int active;
    private bool registered;

    public bool IsActive => active != 0;

    internal SoundInstance Prepare(uint id, Pcm16SoundBuffer buffer, Func<double> masterVolume, double baseVolume, int basePan)
    {
        lock (gate)
        {
            if (!registered)
            {
                device.RegisterSource(this, AudioBus.SoundEffects);
                registered = true;
            }
            var pcm = new SoftwareAudioVoice(id, buffer, device.MixFormat.SampleRate, masterVolume);
            pcm.SetBaseVolume(baseVolume);
            pcm.SetBasePan(basePan);
            var sound = new ReusableSoundInstance(this, id, pcm);
            prepared.Add(sound);
            return sound;
        }
    }

    internal bool TryReserveLegacy()
    {
        lock (gate)
        {
            if (active + reservedLegacy >= slots.Length) ReclaimFinishedLocked();
            if (active + reservedLegacy >= slots.Length) return false;
            reservedLegacy++;
            return true;
        }
    }

    internal void ReleaseLegacy() { lock (gate) reservedLegacy--; }

    internal bool Play(ReusableSoundInstance sound, bool loop, bool autoRelease)
    {
        lock (gate)
        {
            int slot = sound.Slot;
            if (slot < 0)
            {
                if (active + reservedLegacy >= slots.Length) ReclaimFinishedLocked();
                if (active + reservedLegacy >= slots.Length) return false;
                slot = Array.IndexOf(slots, null);
            }
            if (!sound.Start(slot, loop, autoRelease)) return false;
            if (slots[slot] == null)
            {
                Volatile.Write(ref slots[slot], sound);
                active++;
            }
            return true;
        }
    }

    internal void Stop(ReusableSoundInstance sound, bool release)
    {
        lock (gate)
        {
            Detach(sound);
            sound.StopPlayback(release);
            if (release) prepared.Remove(sound);
        }
    }

    internal void StopAll()
    {
        lock (gate)
        {
            foreach (var sound in slots)
                if (sound != null) Stop(sound, sound.AutoRelease);
        }
    }

    internal void ReleaseSound(uint id)
    {
        lock (gate)
        {
            // HashSet permits removal during enumeration on the supported runtime.
            foreach (var sound in prepared)
                if (sound.Id == id) Stop(sound, true);
            if (prepared.Count == 0) Unregister();
        }
    }

    internal void Reset()
    {
        lock (gate)
        {
            foreach (var sound in prepared) Stop(sound, true);
            Unregister();
        }
    }

    private void Unregister()
    {
        if (!registered) return;
        device.UnregisterSource(this, AudioBus.SoundEffects);
        registered = false;
    }

    internal void SetBaseVolume(uint id, double volume)
    {
        lock (gate) foreach (var sound in prepared) if (sound.Id == id) sound.SetBaseVolume(volume);
    }

    internal void SetBasePan(uint id, int pan)
    {
        lock (gate) foreach (var sound in prepared) if (sound.Id == id) sound.SetBasePan(pan);
    }

    internal void ReclaimFinished()
    {
        if (IsActive) lock (gate) ReclaimFinishedLocked();
    }

    private void ReclaimFinishedLocked()
    {
        if (active == 0) return;
        foreach (var sound in slots)
        {
            if (sound == null || !sound.IsDormant()) continue;
            Detach(sound);
            if (sound.AutoRelease)
            {
                sound.StopPlayback(true);
                prepared.Remove(sound);
            }
        }
    }

    private void Detach(ReusableSoundInstance sound)
    {
        int slot = sound.Slot;
        if (slot < 0) return;
        Volatile.Write(ref slots[slot], null);
        sound.Detach();
        active--;
    }

    public void MixInto(float[] destination, int frameCount)
    {
        if (!IsActive) return;
        for (int i = 0; i < slots.Length; i++)
            Volatile.Read(ref slots[i])?.Mix(i, destination, frameCount);
    }
}

internal sealed class ReusableSoundInstance(ReusableSoundMixer mixer, uint id, SoftwareAudioVoice voice) : SoundInstance
{
    private readonly object playback = new();
    private SoftwareAudioVoice pcm = voice;
    private ReusableSoundMixer owner = mixer;
    internal uint Id => id;
    internal int Slot { get; private set; } = -1;
    internal bool AutoRelease { get { lock (playback) return pcm?.AutoRelease == true; } }

    internal bool Start(int slot, bool loop, bool autoRelease)
    {
        lock (playback)
        {
            if (pcm == null || (pcm.AutoRelease && pcm.IsDormant()) || !pcm.Play(loop, autoRelease)) return false;
            Slot = slot;
            return true;
        }
    }

    internal void Detach() { lock (playback) Slot = -1; }

    internal void StopPlayback(bool release)
    {
        lock (playback)
        {
            pcm?.Stop();
            if (release)
            {
                pcm = null;
                Volatile.Write(ref owner, null);
            }
        }
    }

    internal void Mix(int slot, float[] destination, int frames)
    {
        // A callback may hold a previous slot reference across Stop or reuse. Never
        // block the device thread on a control change, or render that stale assignment.
        if (!Monitor.TryEnter(playback)) return;
        try
        {
            if (slot != Slot || pcm == null) return;
            pcm.MixInto(destination, frames);
            pcm.FinishAtBufferEnd();
        }
        finally { Monitor.Exit(playback); }
    }

    public override bool Play(bool looping) => Play(looping, false);
    public override bool Play(bool looping, bool autoRelease) => Volatile.Read(ref owner)?.Play(this, looping, autoRelease) == true;
    public override void Stop() => Volatile.Read(ref owner)?.Stop(this, false);
    public override bool IsPaused { get { lock (playback) return pcm?.IsPaused == true; } }
    public override void Pause() { lock (playback) pcm?.Pause(); }
    public override void Resume() { lock (playback) pcm?.Resume(); }
    public override void Release() => Volatile.Read(ref owner)?.Stop(this, true);
    public override void AdjustPitch(double steps) { lock (playback) pcm?.AdjustPitch(steps); }
    public override void SetBaseVolume(double volume) { lock (playback) pcm?.SetBaseVolume(volume); }
    public override void SetBasePan(int pan) { lock (playback) pcm?.SetBasePan(pan); }
    public override void SetVolume(double volume) { lock (playback) pcm?.SetVolume(volume); }
    public override void Apply3D(in AudioListener listener, in AudioEmitter emitter) { lock (playback) pcm?.Apply3D(listener, emitter); }
    public override void Clear3D() { lock (playback) pcm?.Clear3D(); }
    public override void SetPan(int position) { lock (playback) pcm?.SetPan(position); }
    public override void SetSoundPosition(int position) { lock (playback) pcm?.SetSoundPosition(position); }
    public override int GetSoundPosition() { lock (playback) return pcm?.GetSoundPosition() ?? 0; }
    public override double GetVolume() { lock (playback) return pcm?.GetVolume() ?? 0; }
    public override bool IsPlaying() { lock (playback) return pcm?.IsPlaying() == true; }
    public override bool IsDormant() { lock (playback) return pcm?.IsDormant() == true; }
    public override bool IsReleased() { lock (playback) return pcm == null || (pcm.AutoRelease && pcm.IsDormant()); }
}
