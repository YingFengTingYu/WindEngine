using WindEngine;
using Vec3 = System.Numerics.Vector3;

internal static class SpatialMediaTests
{
    private static void Check(bool ok) { if (!ok) throw new InvalidOperationException("Spatial media assertion failed."); }

    internal static void Audio()
    {
        var device = new TestAudioDevice();
        using var buffer = new Pcm16SoundBuffer([8192, 8192, 8192, 8192], new AudioFormat(device.MixFormat.SampleRate, 1), device.MixFormat.SampleRate);
        var factory = new SoftwareAudioVoiceFactory(device, 1);
        var listener = new AudioListener(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitY);
        var emitter = new AudioEmitter(Vec3.UnitX * 2);
        foreach (bool prepared in new[] { false, true })
        {
            SoundInstance voice = prepared ? factory.Reusable.Prepare(0, buffer, () => 1d, 1, 0) : factory.CreateVoice(0, buffer, () => 1d);
            voice.Apply3D(listener, emitter);
            Check(voice.Play(true, true));
            var source = device.Sources.Single();
            float[] signal = new float[2];
            source.MixInto(signal, 1);
            Check(signal[0] == 0 && MathF.Abs(signal[1] - .125f) < 1e-5f);
            int cursor = voice.GetSoundPosition();
            voice.Pause();
            Array.Clear(signal);
            factory.Update();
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
            if (prepared) voice.Release(); else factory.DestroyVoice((AudioVoice)voice);
        }
        Check(SpatialMix.Calculate(listener, new AudioEmitter(Vec3.UnitX, -Vec3.UnitX * 20)).Rate > 1);
        Check(SpatialMix.Calculate(listener, new AudioEmitter(Vec3.UnitX, Vec3.UnitX * 20)).Rate < 1);
        Check(SpatialMix.Calculate(listener, new AudioEmitter(Vec3.Zero)).Pan == 0);
    }
}
