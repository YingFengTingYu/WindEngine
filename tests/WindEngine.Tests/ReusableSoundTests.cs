using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using WindEngine;
using WindEngine.Resources;

internal static class ReusableSoundTests
{
    internal static void Run(ResourceRef<SoundClip> resource, TestAudioDevice device, TestApp app)
    {
        SoundInstance[] handles = new SoundInstance[192];
        var pcm = new float[4];
        using (var lease = resource.Load())
        {
            var clip = lease.Value;
            for (int i = 0; i < handles.Length; i++) handles[i] = clip.CreateReusableInstance();
            var mixer = device.Sources.Single();
            Check(!mixer.IsActive && handles.All(h => !h.IsReleased() && !h.IsPlaying()), "Preparation should leave every playback channel free");
            var reserved = new SoundInstance[31];
            for (int i = 0; i < reserved.Length; i++) reserved[i] = clip.CreateInstance();
            var sound = handles[^1];
            Check(sound.Play(true) && !handles[0].Play(false) && clip.CreateInstance() == null, "Reserved channels share the playback limit");
            mixer.MixInto(pcm, 2);
            Check(pcm[0] > 0 && sound.IsPlaying(), "A prepared looping clip reaches the device");
            sound.Stop();
            Check(handles[0].Play(false) && !sound.Play(false), "Stopping immediately frees one channel");
            mixer.MixInto(pcm, 2);
            Check(handles[0].IsDormant() && !handles[0].IsPlaying() && sound.Play(false), "The final PCM sample frees one-shot capacity");
            sound.Stop();
            foreach (var instance in reserved) instance.Release();
            for (int i = 0; i < 32; i++) Check(handles[i].Play(true), "All 32 prepared loops can play");
            Check(!handles[32].Play(false) && !handles[32].IsReleased(), "The 33rd voice may retry later");
            app.SetActive(false);
            Check(handles.Take(32).All(h => !h.IsPlaying() && !h.IsReleased()), "Backgrounding stops retained loops");
            app.SetActive(true);
            Check(handles[32].Play(false, true), "One-shot with automatic release");
            mixer.MixInto(pcm, 2);
            Check(handles[32].IsReleased() && !handles[32].Play(false), "Automatically released handles cannot replay");
            Check(sound.Play(false, true), "Explicit stop cancels automatic release");
            sound.Stop();
            Check(sound.Play(false), "Explicit stop retains the prepared handle");
            sound.SetPan(-10000);
            sound.SetVolume(.5);
            sound.AdjustPitch(0);
            Array.Clear(pcm);
            mixer.MixInto(pcm, 1);
            Check(pcm[0] > 0 && pcm[1] == 0 && sound.GetSoundPosition() == 4, "Prepared PCM supports volume, pan and cursor position");
            Check(sound.Play(false) && sound.GetSoundPosition() == 0, "Replaying starts at the first sample");
            Measure(sound, mixer, pcm, 20000);
            long bytes = Measure(sound, mixer, pcm, 100000);
            Check(bytes == 0, $"Prepared playback allocated {bytes} bytes after warm-up");
            Console.WriteLine($"Prepared sound Play/mix/Stop, 20000 warm-up and 100000 measured on thread {Environment.CurrentManagedThreadId}: {bytes} B.");

            using var start = new ManualResetEventSlim();
            using var running = new ManualResetEventSlim();
            var render = Task.Run(() =>
            {
                float[] block = new float[256];
                start.Set();
                running.Wait();
                for (int i = 0; i < 20000; i++) mixer.MixInto(block, 128);
                Check(block.All(float.IsFinite), "Concurrent mixing must produce finite output");
            });
            start.Wait();
            running.Set();
            for (int i = 0; i < 20000; i++)
            {
                Check(sound.Play(true), "Concurrent render and replay");
                sound.Stop();
            }
            render.GetAwaiter().GetResult();
            Check(sound.Play(true), "Release a clip with an active loop");
        }
        Check(handles.All(h => h.IsReleased() && !h.Play(false)) && device.Sources.Count == 0, "Unloading invalidates idle and playing prepared handles");
        using var reload = resource.Load();
        var replacement = reload.Value.CreateReusableInstance();
        Check(replacement.Play(false) && !handles[0].Play(false), "Reloading a clip cannot reactivate an old handle");
        replacement.Release();
        Check(replacement.IsReleased() && !replacement.Play(false), "Explicit release is final");
    }

    private static long Measure(SoundInstance sound, IPcmSource mixer, float[] pcm, int count)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++)
        {
            if (!sound.Play(false)) throw new InvalidOperationException("Expected a free channel");
            Array.Clear(pcm);
            mixer.MixInto(pcm, 2);
            sound.Stop();
        }
        return GC.GetAllocatedBytesForCurrentThread() - start;
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
