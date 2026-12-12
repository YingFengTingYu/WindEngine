using WindEngine.Resources;

namespace WindEngine
{
    // The host owns the device; this service owns all voices and music players registered on it.
    public sealed class AudioService : IDisposable
    {
        private readonly IAudioDevice device;
        internal VoiceSoundManager Sounds { get; }
        internal MusicPlayer Music { get; }

        private bool disposed;
        public AudioService(IAudioDevice device, MusicDecoderRegistry decoders = null)
        {
            this.device = device ?? throw new ArgumentNullException(nameof(device));
            Sounds = new VoiceSoundManager(new SoftwareAudioVoiceFactory(device));
            Sounds.Enable(true);
            Music = new MusicPlayer(device, decoders ?? MusicDecoderRegistry.CreateDefault());
        }

        public double SoundVolume { get => Sounds.GetMasterVolume(); set => Sounds.SetMasterVolume(value); }

        public void SetMusicVolume(double volume) => Music.SetVolume(volume);
        internal void Update()
        {
            Sounds.Update();
            Music.Update();
            this.device.PumpAudio();
        }

        internal void SetActive(bool active)
        {
            if (active)
            {
                Music.ResumeFromBackground();
            }
            else
            {
                Sounds.StopAllSounds();
                Music.SuspendForBackground();
            }
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(Music.Dispose);
            cleanup.Run(Sounds.Release);
            cleanup.ThrowIfFailed("Audio cleanup failed.");
        }
    }

    public sealed class SoundClip : IDisposable
    {
        private readonly VoiceSoundManager sounds;
        private readonly uint id;
        private bool disposed;
        internal SoundClip(VoiceSoundManager sounds, uint id)
        {
            this.sounds = sounds;
            this.id = id;
        }

        public SoundInstance CreateInstance()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return this.sounds.GetSoundInstance(this.id);
        }

        /// <summary>Prepare a replayable sound without reserving a playback channel.
        /// Play returns false when all channels are in use. Stop or natural completion returns the channel.</summary>
        public SoundInstance CreateReusableInstance()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return this.sounds.CreateReusableInstance(this.id);
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.sounds.ReleaseSound(this.id);
            this.disposed = true;
        }
    }

    public sealed class MusicTrack : IDisposable
    {
        private readonly MusicPlayer music;
        private readonly int id;
        private bool disposed;
        internal MusicTrack(MusicPlayer music, int id)
        {
            this.music = music;
            this.id = id;
        }

        private int TrackId
        {
            get
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return id;
            }
        }

        public bool IsPlaying => music.IsPlaying(TrackId) && !music.IsPausing(id);
        public bool IsPaused => music.IsPausing(TrackId);
        public TimeSpan Position => TimeSpan.FromSeconds(music.GetMusicPositionSeconds(TrackId));
        public TimeSpan Duration => TimeSpan.FromSeconds(music.GetMusicDurationSeconds(TrackId));
        public bool CanSeek => music.CanSeekMusic(TrackId);
        public void Pause() => music.PauseMusic(TrackId);
        public void Resume() => music.ResumeMusic(TrackId);
        public void SetVolume(double volume) => music.SetSongVolume(TrackId, volume);
        public void SetVolumeLimit(double volume) => music.SetSongMaxVolume(TrackId, volume);

        /// <summary>Starts at the beginning, raising the normalized volume on each audio-service update.</summary>
        public void FadeIn(double volumePerUpdate, bool loop = true) =>
            music.FadeIn(TrackId, 0, FadeStep(volumePerUpdate), loop);

        public void FadeOut(double volumePerUpdate, bool stopWhenSilent = true) =>
            music.FadeOut(TrackId, stopWhenSilent, FadeStep(volumePerUpdate));

        private static double FadeStep(double value) => double.IsFinite(value) && value > 0
            ? value : throw new ArgumentOutOfRangeException(nameof(value));

        /// <summary>Moves playback and any supplied synchronized layers under the same mixer lock.</summary>
        public bool TrySeek(TimeSpan position, MusicTrack layer1 = null, MusicTrack layer2 = null)
        {
            return music.SeekMusic(TrackId, position.TotalSeconds, LayerId(layer1), LayerId(layer2));
        }

        private int LayerId(MusicTrack layer)
        {
            if (layer is null) return -1;
            if (layer.music != music) throw new ArgumentException("Synchronized layers must use the same mixer.", nameof(layer));
            return layer.TrackId;
        }

        /// <summary>Tracker module tempo. Sampled audio returns zero.</summary>
        public int BeatsPerMinute => music.GetMusicBPM(TrackId);
        public int TicksPerRow => music.GetMusicSpeed(TrackId);
        public void SetTrackerTempo(int beatsPerMinute) => music.SetMusicBPM(TrackId, beatsPerMinute);
        public void SetTrackerTicksPerRow(int ticks) => music.SetMusicSpeed(TrackId, ticks);
        public void SetTrackerChannelVolume(int channel, float volume) => music.SetMusicTrackVolume(TrackId, channel, volume);
        /// <summary>Zero-based order in the sequence and row in the current pattern.</summary>
        public (int Order, int Row)? TrackerPosition => music.GetTrackerPosition(TrackId);
        public void SetTrackerGain(double gain) => music.SetMusicAmplify(TrackId, gain);
        public void PlayFromPatternOrder(int order, double volume = 1, bool loop = true) =>
            music.PlayMusicFromOrder(TrackId, order, volume, loop);
        public void JumpToPatternOrder(int order) => music.SetMusicOrderPosition(TrackId, order);

        public void Play(bool loop = true)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            this.music.PlayMusic(this.id, loop);
        }

        public void Stop()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            this.music.StopMusic(this.id);
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.music.UnloadMusic(this.id);
            this.disposed = true;
        }
    }

    public sealed class SoundResourceLoader(AudioService audio) : IResourceLoader<SoundClip>
    {
        public string Type => "wind.sound";
        public int FormatVersion => 1;

        public SoundClip Load(ResourceLoadContext context, ResourcePayload payload)
        {
            int id = audio.Sounds.GetFreeSoundId();
            if (id < 0 || !audio.Sounds.LoadSound((uint)id, payload.Bytes))
            {
                throw new InvalidDataException($"Unable to load sound: {context.Descriptor.Id}");
            }

            return new SoundClip(audio.Sounds, (uint)id);
        }
    }

    public sealed class MusicResourceLoader(AudioService audio) : IResourceLoader<MusicTrack>
    {
        public string Type => "wind.music";
        public int FormatVersion => 1;

        public MusicTrack Load(ResourceLoadContext context, ResourcePayload payload)
        {
            int id = audio.Music.GetFreeMusicId();
            string extension = context.Descriptor.Properties.GetValueOrDefault("extension") ?? Path.GetExtension(context.Descriptor.Path);
            if (id < 0 || !audio.Music.LoadMusicData(id, payload.Bytes, extension))
            {
                throw new InvalidDataException($"Unable to load music {context.Descriptor.Id}: {audio.Music.LastLoadError}");
            }

            return new MusicTrack(audio.Music, id);
        }
    }
}
