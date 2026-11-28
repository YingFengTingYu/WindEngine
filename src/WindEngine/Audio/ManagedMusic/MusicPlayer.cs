using System;
using System.Collections.Generic;
using System.IO;

namespace WindEngine
{
    public sealed class MusicPlayer : MusicInterface
    {
        private const int MaxMusicIds = 2048;
        private readonly HashSet<int> backgroundPausedTrackIds = [];
        private readonly Dictionary<int, MusicPlayback> musicTracks = [];
        private readonly IAudioDevice audioEngine;
        private readonly MusicDecoderRegistry decoders;
        private double globalVolume = 1.0;
        private bool disposed;
        public MusicPlayer(IAudioDevice audioDevice, MusicDecoderRegistry decoders)
        {
            this.decoders = decoders ?? throw new ArgumentNullException(nameof(decoders));
            this.audioEngine = audioDevice ?? throw new ArgumentNullException(nameof(audioDevice));
            if (audioDevice.MixFormat.ChannelCount != MusicPlayback.StereoChannels)
            {
                throw new ArgumentException("The music mixer requires stereo output.", nameof(audioDevice));
            }
        }

        public override void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            UnloadAllMusic();
        }

        /// <summary>Describes the last failed load; a failed replacement preserves the previous song.</summary>
        public string LastLoadError { get; private set; }

        /// <summary>Loads MO3 or the game's existing Ogg stream format from resident memory.</summary>
        public bool LoadMusicData(int songId, ReadOnlyMemory<byte> data, string extension)
        {
            LastLoadError = null;
            if (this.disposed)
            {
                LastLoadError = "The managed music interface has been disposed.";
                return false;
            }

            MusicPlayback track;
            try
            {
                track = this.decoders.Get(extension).Create(songId, data, GetGlobalVolume, this.audioEngine.MixFormat.SampleRate);
            }
            catch (Exception ex)
            {
                LastLoadError = ex.Message;
                return false;
            }

            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                this.backgroundPausedTrackIds.Remove(songId);
                if (this.musicTracks.Remove(songId, out MusicPlayback oldTrack))
                {
                    this.audioEngine.UnregisterSource(oldTrack, AudioBus.Music);
                    oldTrack.Dispose();
                }

                this.musicTracks.Add(songId, track);
                this.audioEngine.RegisterSource(track, AudioBus.Music);
            });
            return true;
        }

        public override void PlayMusic(int songId)
        {
            PlayMusic(songId, 0, true);
        }

        public override void PlayMusic(int songId, bool loop)
        {
            PlayMusic(songId, 0, loop);
        }

        public override void PlayMusic(int songId, int offset, bool loop)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    this.IsStopped = false;
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                    track.Play(offset, loop);
                }
            });
        }

        public override void StopMusic(float fadeOutSeconds)
        {
            StopAllMusic();
        }

        public override void StopMusic(int songId)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.Stop();
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                }
            });
        }

        public override void StopMusic()
        {
            StopAllMusic();
        }

        public override void StopAllMusic()
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                foreach (MusicPlayback track in this.musicTracks.Values)
                {
                    track.Stop();
                }

                this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                this.IsStopped = true;
            });
        }

        public override void PauseMusic(int songId)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.Pause();
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                }
            });
        }

        public override void PauseMusic()
        {
            PauseAllMusic();
        }

        public override void PauseAllMusic()
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                foreach (MusicPlayback track in this.musicTracks.Values)
                {
                    track.Pause();
                }

                this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
            });
        }

        public override void SuspendForBackground()
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                this.backgroundPausedTrackIds.Clear();
                foreach ((int songId, MusicPlayback track) in this.musicTracks)
                {
                    if (!track.IsPlaying || track.IsPaused)
                    {
                        continue;
                    }

                    track.Pause();
                    this.backgroundPausedTrackIds.Add(songId);
                }

                this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
            });
        }

        public override void ResumeMusic(int songId)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    this.IsStopped = false;
                    track.Resume();
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                }
            });
        }

        public override void ResumeMusic()
        {
            ResumeAllMusic();
        }

        public override void ResumeAllMusic()
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                foreach (MusicPlayback track in this.musicTracks.Values)
                {
                    track.Resume();
                }

                this.IsStopped = false;
                this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
            });
        }

        public override void ResumeFromBackground()
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                foreach (int songId in this.backgroundPausedTrackIds)
                {
                    if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                    {
                        track.Resume();
                    }
                }

                this.backgroundPausedTrackIds.Clear();
                this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
            });
        }

        public override void FadeIn(int songId, int offset, double speed, bool loop)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    this.IsStopped = false;
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                    track.Play(offset, loop);
                    track.SetVolume(0.0);
                    track.VolumeAdd = Math.Abs(speed);
                    track.StopOnFade = false;
                }
            });
        }

        public override void FadeOut(int songId, bool stopSong, double speed)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track) && track.Volume > 0.0)
                {
                    track.VolumeAdd = -Math.Abs(speed);
                    track.StopOnFade = stopSong;
                }
            });
        }

        public override void FadeOutAll(bool stopSong, double speed)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                foreach (MusicPlayback track in this.musicTracks.Values)
                {
                    track.VolumeAdd -= Math.Abs(speed);
                    track.StopOnFade = stopSong;
                }
            });
        }

        public override void UnloadMusic(int songId)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                this.backgroundPausedTrackIds.Remove(songId);
                if (this.musicTracks.Remove(songId, out MusicPlayback track))
                {
                    this.audioEngine.UnregisterSource(track, AudioBus.Music);
                    track.Dispose();
                }
            });
        }

        public override void UnloadAllMusic()
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                foreach (MusicPlayback track in this.musicTracks.Values)
                {
                    this.audioEngine.UnregisterSource(track, AudioBus.Music);
                    track.Dispose();
                }

                this.backgroundPausedTrackIds.Clear();
                this.musicTracks.Clear();
            });
        }

        public override bool IsPlaying(int songId)
        {
            return this.musicTracks.TryGetValue(songId, out MusicPlayback track) && track.IsPlaying;
        }

        public override bool IsPausing(int songId)
        {
            return this.musicTracks.TryGetValue(songId, out MusicPlayback track) && track.IsPaused;
        }

        public override bool HasMusic(int songId)
        {
            return this.musicTracks.ContainsKey(songId);
        }

        public override bool IsStream(int songId)
        {
            return this.musicTracks.TryGetValue(songId, out MusicPlayback track) && track.IsStream;
        }

        internal (int Order, int Row)? GetTrackerPosition(int songId)
        {
            (int, int)? position = null;
            audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (musicTracks.TryGetValue(songId, out var track)) position = track.TrackerPosition;
            });
            return position;
        }

        public override uint GetMusicOrder(int songId)
        {
            uint order = uint.MaxValue;
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    order = track.GetMusicOrder();
                }
            });
            return order;
        }

        public override double GetMusicPositionSeconds(int songId)
        {
            double position = 0.0;
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    position = track.GetPositionSeconds();
                }
            });
            return position;
        }

        public override double GetMusicDurationSeconds(int songId)
        {
            double duration = 0.0;
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    duration = track.GetDurationSeconds();
                }
            });
            return duration;
        }

        public override bool CanSeekMusic(int songId)
        {
            bool canSeek = false;
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                canSeek = this.musicTracks.TryGetValue(songId, out MusicPlayback track) && track.IsPlaying && track.GetDurationSeconds() > 0;
            });
            return canSeek;
        }

        public override bool SeekMusic(int mainSongId, double seconds, int drumsSongId = -1, int hihatsSongId = -1)
        {
            if (!double.IsFinite(seconds))
            {
                return false;
            }

            bool changed = false;
            // 所有层在同一把锁内定位，防止解码线程混入新旧位置的音轨。
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (!this.musicTracks.TryGetValue(mainSongId, out MusicPlayback main) || !main.IsPlaying || !main.SetPositionSeconds(seconds))
                {
                    return;
                }

                if (drumsSongId != mainSongId && this.musicTracks.TryGetValue(drumsSongId, out MusicPlayback drums) && drums.IsPlaying)
                {
                    SeekLayer(drums, main.GetPositionSeconds());
                }

                if (hihatsSongId != mainSongId && hihatsSongId != drumsSongId && this.musicTracks.TryGetValue(hihatsSongId, out MusicPlayback hihats) && hihats.IsPlaying)
                {
                    SeekLayer(hihats, main.GetPositionSeconds());
                }

                this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                changed = true;
            });
            return changed;
        }

        private static void SeekLayer(MusicPlayback track, double seconds)
        {
            double duration = track.GetDurationSeconds();
            // 夜晚鼓点等短循环层按自身周期定位，保持与主旋律相同的节拍位置。
            track.SetPositionSeconds(track.Loop && duration > 0 ? seconds % duration : seconds);
        }

        public override int GetMusicBPM(int songId)
        {
            int bpm = 0;
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    bpm = track.GetMusicBpm();
                }
            });
            return bpm;
        }

        public override void SetMusicBPM(int songId, int bpm)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetMusicBpm(bpm);
                }
            });
        }

        public override int GetMusicSpeed(int songId)
        {
            int speed = 0;
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    speed = track.GetMusicSpeed();
                }
            });
            return speed;
        }

        public override void SetMusicSpeed(int songId, int speed)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetMusicSpeed(speed);
                }
            });
        }

        public override void SetMusicTrackVolume(int songId, int trackInput, float volume)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetTrackVolume(trackInput, volume);
                }
            });
        }

        public override void PlayMusicFromOrder(int songId, int orderOffset, double volume, bool loop)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    this.IsStopped = false;
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                    track.PlayFromOrder(orderOffset, loop);
                    track.SetVolume(volume);
                }
            });
        }

        public override void SetMusicOrderPosition(int songId, int order)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetOrderPosition(order);
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                }
            });
        }

        public override void SetMusicDecodePosition(int songId, int position)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetDecodePosition(position);
                    this.audioEngine.DiscardBufferedAudio(AudioBus.Music);
                }
            });
        }

        public override void SetVolume(double volume)
        {
            System.Threading.Volatile.Write(ref this.globalVolume, Math.Clamp(volume, 0.0, 1.0));
        }

        public override void SetSongVolume(int songId, double volume)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetVolume(volume);
                }
            });
        }

        public override void SetSongMaxVolume(int songId, double maxVolume)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetMaxVolume(maxVolume);
                }
            });
        }

        public override void SetMusicAmplify(int songId, double amp)
        {
            this.audioEngine.WithAudioLock(AudioBus.Music, () =>
            {
                if (this.musicTracks.TryGetValue(songId, out MusicPlayback track))
                {
                    track.SetAmplify(amp);
                }
            });
        }

        public override void Update()
        {
            this.audioEngine.TryWithAudioLock(AudioBus.Music, () =>
            {
                foreach (MusicPlayback track in this.musicTracks.Values)
                {
                    track.UpdateFade();
                }
            });
            CommitChanges();
        }

        public override void CommitChanges()
        {
            this.audioEngine.PumpAudio();
        }

        public override int GetFreeMusicId()
        {
            for (int i = 0; i < MaxMusicIds; i++)
            {
                if (!this.musicTracks.ContainsKey(i))
                {
                    return i;
                }
            }

            return -1;
        }

        private double GetGlobalVolume()
        {
            return System.Threading.Volatile.Read(ref this.globalVolume);
        }
    }
}
