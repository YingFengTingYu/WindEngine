using WindEngine.Audio;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using WindEngine.Platforms.Android.Audio;

internal static class AudioTests
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    internal static byte[] Wave(int frames)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(44100);
        writer.Write(88200);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(frames * 2);
        for (int i = 0; i < frames; i++) writer.Write((short)16384);
        return stream.ToArray();
    }

    private static float Sample(IPcmSource source)
    {
        float[] pcm = new float[2];
        source.MixInto(pcm, 1);
        Check(pcm[0] == pcm[1], "Expected stereo duplication.");
        return pcm[0];
    }

    internal static void Effects()
    {
        TestAudioDevice device = new();
        using var audio = new AudioService(device, voiceLimit: 1);
        Throws<ArgumentOutOfRangeException>(() => new AudioService(device, voiceLimit: 0));
        Throws<InvalidDataException>(() => audio.LoadSound(Wave(0)));
        Throws<ArgumentException>(() => new Pcm16SoundBuffer([1], device.MixFormat, 44100));
        using var clip = audio.LoadSound(Wave(4));
        device.FailRegistration = true;
        Throws<IOException>(() => clip.CreateInstance());
        Throws<IOException>(() => audio.LoadMusic(Wave(4), "wav"));
        Check(device.Sources.Count == 0, "A failed registration must detach both kinds of source.");
        device.FailRegistration = false;
        var one = clip.CreateInstance();
        var next = clip.CreateReusableInstance();
        var mixer = device.Sources.Single();
        Check(!next.Play(false) && one.Play(false, true), "Reservation excludes prepared handles.");
        audio.SoundVolume = .5;
        audio.SoundVolume = audio.SoundVolume;
        Check(audio.SoundVolume == .5 && Math.Abs(Sample(mixer) - .1625f) < 1e-6, "Headroom applied once.");
        audio.SoundVolume = 0;
        Check(Sample(mixer) == 0 && one.GetSoundPosition() == 4, "Mute advances the cursor.");
        one.Pause();
        audio.Update();
        Check(!next.Play(false) && Sample(mixer) == 0 && one.GetSoundPosition() == 4, "Pause retains the slot.");
        audio.SoundVolume = 1;
        one.Resume();
        one.SetSoundPosition(7);
        Check(one.GetSoundPosition() == 6 && Sample(mixer) > 0 && one.IsReleased(), "Exact final frame.");
        one.Stop();
        Check(!one.Play(true) && next.Play(true), "A completed auto-release cannot be undone.");
        one.Release();
        one.Release();
        one.SetVolume(0);
        Check(Sample(mixer) > 0 && next.IsPlaying(), "A stale handle cannot control its successor.");
        next.Stop();
        var reserved = clip.CreateInstance();
        Check(reserved.Play(false) && !next.Play(false), "Channel returned on Stop.");
        mixer.MixInto(new float[8], 4);
        Check(reserved.IsDormant() && next.Play(true), "Retained completion returns capacity.");
        next.Pause();
        clip.Dispose();
        Check(next.IsReleased() && reserved.IsReleased() && Sample(mixer) == 0, "Unload invalidates every handle.");
        Throws<ObjectDisposedException>(() => clip.CreateInstance());
        using var replacement = audio.LoadSound(Wave(2));
        var live = replacement.CreateInstance();
        Check(live.Play(true) && !reserved.Play(true), "Reload is independent.");
        audio.Dispose();
        Check(live.IsReleased() && device.Sources.Count == 0, "Service shutdown releases borrowed sources.");
    }

    internal static void Transport()
    {
        var device = new TestAudioDevice();
        using var audio = new AudioService(device);
        var data = Wave(4410);
        using var main = audio.LoadMusic(data, ".WAV");
        var source = device.Sources.Single();
        Throws<InvalidDataException>(() => audio.LoadMusic(new byte[1], "wav"));
        Check(device.Sources.Single() == source, "A failed load leaves previous tracks intact.");
        main.FadeIn(.25);
        audio.CommitChanges();
        Check(Sample(source) == 0, "Explicit commit does not step a fade.");
        audio.Update();
        audio.MusicVolume = .5;
        Check(Math.Abs(Sample(source) - .0625) < 1e-6, "Dynamic master gain.");
        main.FadeOut(.25);
        main.Pause();
        audio.Update();
        main.Resume();
        Check(main.IsPlaying, "Paused fades do not progress.");
        audio.Update();
        Check(!main.IsPlaying, "Stop at exact zero.");
        main.Play(false);
        source.MixInto(new float[8820], 4410);
        Check(!main.IsPlaying, "WAV ends on its last sample.");
        main.Play();
        using var layer = audio.LoadMusic(Wave(882), "wav");
        using var manual = audio.LoadMusic(data, "wav");
        manual.Play();
        manual.Pause();
        layer.Play();
        audio.SetActive(false);
        audio.SetActive(false);
        audio.SetActive(true);
        Check(main.IsPlaying && layer.IsPlaying && manual.IsPaused, "Resume only background-paused tracks.");
        using (var effect = audio.LoadSound(Wave(4)))
        using (var voice = effect.CreateReusableInstance())
        {
            audio.SetActive(false);
            main.Pause();
            layer.Stop();
            layer.Play();
            manual.Resume();
            using var late = audio.LoadMusic(data, "wav");
            late.FadeIn(.5);
            audio.Update();
            Check(!voice.Play(true) && layer.IsPaused && manual.IsPaused && late.IsPaused,
                "Late commands cannot restart muted background playback.");
            manual.Pause();
            audio.SetActive(true);
            Check(main.IsPaused && layer.IsPlaying && manual.IsPaused && late.IsPlaying && voice.Play(true),
                "Foreground restores only outstanding play requests.");
            main.Resume();
        }
        Check(main.TrySeek(TimeSpan.FromMilliseconds(75), layer, manual), "Seek under a shared lock.");
        Check(Math.Abs(layer.Position.TotalMilliseconds - 15) < .05 &&
              Math.Abs(manual.Position.TotalMilliseconds - 75) < .05 && manual.IsPaused, "Short loop wraps independently.");
        var before = main.Position;
        using var other = new AudioService(device);
        using var foreign = other.LoadMusic(data, "wav");
        Throws<ArgumentException>(() => main.TrySeek(TimeSpan.Zero, foreign));
        layer.Dispose();
        Throws<ObjectDisposedException>(() => main.TrySeek(TimeSpan.Zero, layer));
        Check(main.Position == before, "Invalid layer cannot partially seek the main track.");
        Throws<NotSupportedException>(() => audio.LoadMusic(data, "mod"));
        audio.Dispose();
        Throws<ObjectDisposedException>(() => main.Play());
        Check(device.Sources.Count == 1, "Shutdown leaves a second owner intact.");
        foreign.Play();
        Check(Sample(device.Sources.Single()) > 0, "Other owner still produces PCM.");
    }

    internal static void Streams()
    {
        var registry = MusicDecoderRegistry.CreateDefault();
        Throws<ArgumentException>(() => registry.Register(new VorbisMusicDecoder()));
        foreach (var name in new[] { "ogg-endian.ogg", "mp3-mono-tone.mp3" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", name));
            var decoder = registry.Get(Path.GetExtension(name));
            using var track = decoder.Create(bytes, () => 1, 44100);
            int frames = (int)Math.Ceiling(track.GetDurationSeconds() * 44100 - 1e-7);
            float[] reference = new float[frames * 2];
            track.Play(false);
            track.MixInto(reference, frames);
            Check(!track.IsActive && reference.Any(v => v > .01), name + " exact end");
            track.Play();
            int cursor = 0;
            int[] sizes = [1, 127, 512, 3, 4097, 26];
            for (int i = 0; cursor < frames + 512; i++)
            {
                int size = sizes[i % sizes.Length];
                var pcm = new float[size * 2];
                track.MixInto(pcm, size);
                for (int j = 0; j < pcm.Length; j++)
                    if (Math.Abs(pcm[j] - reference[(cursor * 2 + j) % reference.Length]) > 1e-5)
                        throw new InvalidOperationException($"{name} PCM mismatch at {cursor * 2 + j}.");
                cursor += size;
            }
            Check(track.IsActive && track.SetPositionSeconds(.1), name + " seek after wrap");
            Check(Math.Abs(track.GetPositionSeconds() - .1) < .001, name + " position");
            Throws<ArgumentOutOfRangeException>(() => track.MixInto(new float[1], 1));
        }
    }

    private sealed class Signal : IPcmSource
    {
        public bool IsActive => true;
        internal int Calls;
        internal float Value = .25f;
        public void MixInto(float[] destination, int frameCount)
        {
            for (int i = 0; i < frameCount * 2; i++) destination[i] += Value;
            Interlocked.Increment(ref Calls);
        }
    }

    internal static void Buffers()
    {
        AudioFormat format = new(48000, 2);
        using var bus = new BufferedPcmBus(format, 3, 7, 10, false);
        var source = new Signal();
        bus.RegisterSource(source);
        Check(NoFrames(bus), "An unprimed bus contributes silence.");
        float[] block = new float[20];
        for (int i = 0; i < 20; i++)
        {
            Array.Fill(block, 1f);
            bus.Pump();
            bus.MixInto(block, 10);
            Check(block[..14].All(x => x == 1.25f) && block[14..].All(x => x == 1), "Ring wrap and partial underrun.");
        }
        bus.Pump();
        bus.Discard();
        Check(NoFrames(bus), "No stale samples after discard.");
        bus.Pump();
        var reader = Task.Run(() =>
        {
            var mix = new float[14];
            for (int i = 0; i < 30000; i++)
            {
                Array.Fill(mix, 1f);
                bus.MixInto(mix, 7);
                foreach (var value in mix)
                    Check(value is 1 or 1.25f or 1.5f, "Discard corrupted another source.");
            }
        });
        for (int i = 0; i < 5000; i++)
        {
            bus.Discard();
            source.Value = (i & 1) == 0 ? .25f : .5f;
            bus.Pump();
        }
        reader.GetAwaiter().GetResult();
        bus.UnregisterSource(source);
        bus.Pump();
        Check(NoFrames(bus), "No queued music after unregister.");

        using var background = new BufferedPcmBus(format, 4, 8, 16, true);
        var producer = new Signal();
        background.RegisterSource(producer);
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref producer.Calls) >= 2, 3000), "Background fill without ticks.");
        background.MixInto(block, 8);
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref producer.Calls) >= 3, 3000), "Background refill without ticks.");
    }

    private static bool NoFrames(BufferedPcmBus bus)
    {
        var pcm = new float[2];
        bus.MixInto(pcm, 1);
        return pcm[0] == 0 && pcm[1] == 0;
    }

    internal static void AndroidOutput()
    {
        using var bus = new AndroidMusicPcmBus(new(48000, 2), 8, 16, 32, false, false);
        var source = new Signal();
        bus.RegisterSource(source);
        var block = new float[16];
        bus.Pump();
        bus.MixInto(block, 8);
        Check(source.Calls == 2 && block.All(v => v == .25f), "AAudio consumes pre-rendered samples.");
        bus.UseOpenSlOutput();
        source.Value = .75f;
        Array.Clear(block);
        bus.MixInto(block, 8);
        Check(source.Calls == 2 && block.All(v => v == .25f), "Switching producers must drain the old queue before decoding more.");
        source.Value = .25f;
        bus.Discard();
        Array.Clear(block);
        bus.MixInto(block, 8);
        Check(block.All(v => v == 0), "Feeder defers after discard.");
        bus.Pump();
        Check(source.Calls == 2, "Output-driven commit does not decode.");
        bus.MixInto(block, 8);
        bus.MixInto(block, 8);
        Check(source.Calls == 4 && block.All(v => v == .5f), "Switched feeder renders independently.");
    }
}
