using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace WindEngine.Platforms.Unity;

internal sealed class UnityAudioDevice : IAudioDevice, IDisposable
{
    private readonly object gate = new();
    private readonly List<IPcmSource> sources = new();
    private readonly AudioSource output;
    private readonly AudioClip clip;
    private readonly AudioOutputLimiter limiter;
    public AudioFormat MixFormat { get; }
    public UnityAudioDevice(GameObject owner)
    {
        int rate = AudioSettings.outputSampleRate;
        if (rate < 1) rate = 48000;
        MixFormat = new AudioFormat(rate, 2);
        limiter = new AudioOutputLimiter(rate);
        clip = AudioClip.Create("WindEngine stereo", rate, 2, rate, true, Mix);
        output = owner.AddComponent<AudioSource>();
        output.playOnAwake = false; output.loop = true; output.clip = clip;
        output.Play();
    }
    private void Mix(float[] samples)
    {
        Array.Clear(samples);
        lock (gate)
        {
            foreach (var source in sources) if (source.IsActive) source.MixInto(samples, samples.Length / 2);
            limiter.ProcessFloat32(samples, samples.Length / 2);
        }
    }
    public void RegisterSource(IPcmSource source, AudioBus bus) { lock (gate) sources.Add(source); }
    public void UnregisterSource(IPcmSource source, AudioBus bus) { lock (gate) sources.Remove(source); }
    public void WithAudioLock(AudioBus bus, Action action) { lock (gate) action(); }
    public bool TryWithAudioLock(AudioBus bus, Action action)
    {
        if (!Monitor.TryEnter(gate)) return false;
        try { action(); return true; } finally { Monitor.Exit(gate); }
    }
    public void DiscardBufferedAudio(AudioBus bus) { }
    public void FlushAudio() { }
    public void PumpAudio() { }
    public void Dispose()
    {
        if (output) { output.Stop(); output.clip = null; UnityEngine.Object.Destroy(output); }
        lock (gate) sources.Clear();
        UnityEngine.Object.Destroy(clip);
    }
}
