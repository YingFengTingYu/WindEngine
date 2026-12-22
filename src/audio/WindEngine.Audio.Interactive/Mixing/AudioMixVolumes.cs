namespace WindEngine.Audio.Interactive;

public sealed partial class AudioEventPlayer
{
    private float musicVolume = 1;
    private float soundVolume = 1;

    public float MusicVolume
    {
        get => musicVolume;
        set
        {
            SetVoiceVolume(ref musicVolume, value, musicVoice: true);
        }
    }

    public float SoundVolume
    {
        get => soundVolume;
        set => SetVoiceVolume(ref soundVolume, value, musicVoice: false);
    }

    private void SetVoiceVolume(ref float current, float gain, bool musicVoice)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!float.IsFinite(gain) || gain is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(gain));
        if (current == gain) return;
        current = gain;
        if (musicVoice) track?.SetVolume(TrackLevel());
        ApplyOutputLevels();
        foreach (var sound in sounds)
        {
            if (sound.MusicVoice == musicVoice) ApplyVoiceProperties(sound);
        }
    }
}
