using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using WindEngine.Audio.Mixing;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Geometry;
using WindEngine;
using Vec3 = System.Numerics.Vector3;

internal static class SpatialMediaTests
{
    private static void Check(bool ok) { if (!ok) throw new InvalidOperationException("Spatial media assertion failed."); }

    internal static void Audio()
    {
        var device = new TestAudioDevice();
        var buffer = new Pcm16SoundBuffer([8192, 8192, 8192, 8192], new AudioFormat(device.MixFormat.SampleRate, 1), device.MixFormat.SampleRate);
        using var mixer = new SoundMixer(device, 1);
        using var clip = mixer.Load(buffer);
        var listener = new AudioListener(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitY);
        var emitter = new AudioEmitter(Vec3.UnitX * 2);
        foreach (bool prepared in new[] { false, true })
        {
            SoundInstance voice = prepared ? clip.CreateReusableInstance() : clip.CreateInstance();
            voice.SetVolume(1 / .65); // Measure unit gain before effect headroom.
            voice.Apply3D(listener, emitter);
            Check(voice.Play(true, true));
            var source = device.Sources.Single();
            float[] signal = new float[2];
            source.MixInto(signal, 1);
            Check(signal[0] == 0 && MathF.Abs(signal[1] - .125f) < 1e-5f);
            int cursor = voice.GetSoundPosition();
            voice.Pause();
            Array.Clear(signal);
            mixer.ReclaimFinished();
            source.MixInto(signal, 1);
            Check(voice.IsPaused && !voice.IsPlaying() && !voice.IsReleased() && voice.GetSoundPosition() == cursor && signal.All(s => s == 0));
            voice.Resume();
            voice.Apply3D(listener, new AudioEmitter(-Vec3.UnitX));
            source.MixInto(signal, 1);
            Check(signal[0] > .24f && signal[1] == 0 && !voice.IsPaused);
            voice.Clear3D();
            Array.Clear(signal);
            source.MixInto(signal, 1);
            Check(signal[0] == signal[1] && signal[0] > .24f);
            voice.Release();
        }
        Check(SpatialMix.Calculate(listener, new AudioEmitter(Vec3.UnitX, -Vec3.UnitX * 20)).Rate > 1);
        Check(SpatialMix.Calculate(listener, new AudioEmitter(Vec3.UnitX, Vec3.UnitX * 20)).Rate < 1);
        Check(SpatialMix.Calculate(listener, new AudioEmitter(Vec3.Zero)).Pan == 0);
    }

    internal static async Task Capture()
    {
        using var microphone = new Microphone();
        var pending = new TaskCompletionSource<IMicrophoneCapture>(TaskCreationOptions.RunContinuationsAsynchronously);
        microphone.Open = () => pending.Task;
        var start = microphone.StartAsync();
        microphone.Stop();
        var stale = new Source();
        pending.SetResult(stale);
        try { await start; throw new Exception("Late permission revived stopped capture."); } catch (OperationCanceledException) { }
        Check(stale.Closed && microphone.SampleRate == 0);
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        start = microphone.StartAsync();
        microphone.SetActive(false);
        microphone.SetActive(true);
        stale = new Source();
        pending.SetResult(stale);
        try { await start; throw new Exception("Backgrounded permission request resumed capture."); } catch (OperationCanceledException) { }
        Check(stale.Closed && microphone.SampleRate == 0);
        microphone.Open = () => Task.FromException<IMicrophoneCapture>(new UnauthorizedAccessException());
        try { await microphone.StartAsync(); throw new Exception("Permission error lost."); } catch (UnauthorizedAccessException) { }
        var source = new Source();
        microphone.Open = () => Task.FromResult<IMicrophoneCapture>(source);
        await microphone.StartAsync();
        short[] samples = new short[4];
        source.Buffer.Write([1, 2, 3]);
        Check(microphone.Read(samples.AsSpan(0, 2)) == 2 && samples[1] == 2);
        source.Buffer.Write([4, 5, 6, 7]);
        Check(microphone.SampleRate == 44100 && microphone.Read(samples) == 4 && samples.SequenceEqual(new short[] { 4, 5, 6, 7 }));
        source.Buffer.Write([8, 9, 10, 11, 12]);
        Check(microphone.Read(samples) == 4 && samples[0] == 9 && samples[3] == 12);
        microphone.SetActive(false);
        Check(source.Closed && microphone.Read(samples) == 0);
        microphone.SetActive(true);
        Check(microphone.SampleRate == 0);
    }

    private sealed class Source : IMicrophoneCapture
    {
        public int SampleRate => 44100;
        internal readonly MicrophoneBuffer Buffer = new(4);
        internal bool Closed;
        public int Read(Span<short> destination) => Buffer.Read(destination);
        public void Dispose() => Closed = true;
    }

    internal static void Bounds()
    {
        var box = new BoundingBox3D(Vec3.Zero, Vec3.One);
        var sphere = new BoundingSphere3D(Vec3.Zero, 1);
        Check(box.Intersects(new BoundingSphere3D(Vec3.UnitX * 2, 1)) && sphere.Intersects(new BoundingSphere3D(Vec3.UnitX * 2, 1)));
        var ray = new Ray3D(new Vec3(-3, 1, 0), Vec3.UnitX, 3);
        Check(box.TryIntersect(ray, out float hit) && hit == 2);
        Check(sphere.TryIntersect(ray, out hit) && hit == 3);
        Check(!box.TryIntersect(ray with { MaxDistance = 1.99f }, out _));
        Check(!sphere.TryIntersect(ray with { MaxDistance = 2.99f }, out _));
        Check(!box.TryIntersect(ray with { Origin = new(-3, 1.1f, 0) }, out _));
        var inside = new Ray3D(Vec3.Zero, Vec3.UnitX, 0);
        Check(box.TryIntersect(inside, out hit) && hit == 0 && sphere.TryIntersect(inside, out hit) && hit == 0);
    }
}
