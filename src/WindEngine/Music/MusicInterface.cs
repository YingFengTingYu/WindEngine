using System;

namespace WindEngine
{
    public class MusicInterface
    {
        internal const bool MusicLoop = true;
        internal const bool MusicNoLoop = false;
        internal const float MusicNoFade = 0f;
        public bool UserMusicPlaying { get; set; }

        public bool IsStopped;
        protected float DefaultFadeInSeconds;
        protected float DefaultFadeOutSeconds;
        public virtual void Dispose()
        {
        }

        // Platform backgrounding must dispatch to the selected music backend.
        public virtual void SuspendForBackground()
        {
        }

        public virtual void ResumeFromBackground()
        {
        }

        public virtual void PlayMusic(int songId)
        {
            PlayMusic(songId, this.DefaultFadeOutSeconds, this.DefaultFadeInSeconds, true);
        }

        public virtual void PlayMusic(int songId, bool loop)
        {
            PlayMusic(songId, this.DefaultFadeOutSeconds, this.DefaultFadeInSeconds, loop);
        }

        public virtual void PlayMusic(int songId, float fadeInSeconds)
        {
            PlayMusic(songId, this.DefaultFadeOutSeconds, fadeInSeconds, true);
        }

        public virtual void PlayMusic(int songId, float fadeInSeconds, bool loop)
        {
            PlayMusic(songId, this.DefaultFadeOutSeconds, fadeInSeconds, loop);
        }

        public virtual void PlayMusic(int songId, float fadeOutSeconds, float fadeInSeconds)
        {
            PlayMusic(songId, fadeOutSeconds, fadeInSeconds, true);
        }

        public virtual void PlayMusic(int songId, float fadeOutSeconds, float fadeInSeconds, bool loop)
        {
            PlayMusic(songId, 0, fadeOutSeconds, fadeInSeconds, loop);
        }

        public virtual void PlayMusic(int songId, int offset)
        {
            PlayMusic(songId, offset, this.DefaultFadeOutSeconds, this.DefaultFadeInSeconds, true);
        }

        public virtual void PlayMusic(int songId, int offset, bool loop)
        {
            PlayMusic(songId, offset, this.DefaultFadeOutSeconds, this.DefaultFadeInSeconds, loop);
        }

        public virtual void PlayMusic(int songId, int offset, float fadeInSeconds)
        {
            PlayMusic(songId, offset, this.DefaultFadeOutSeconds, fadeInSeconds, true);
        }

        public virtual void PlayMusic(int songId, int offset, float fadeInSeconds, bool loop)
        {
            PlayMusic(songId, offset, this.DefaultFadeOutSeconds, fadeInSeconds, loop);
        }

        public virtual void PlayMusic(int songId, int offset, float fadeOutSeconds, float fadeInSeconds)
        {
            PlayMusic(songId, offset, fadeOutSeconds, fadeInSeconds, true);
        }

        public virtual void PlayMusic(int songid, int offset, float fadeOutSeconds, float fadeinSeconds, bool loop)
        {
        }

        public virtual void StopMusic()
        {
            StopMusic(this.DefaultFadeOutSeconds);
        }

        public virtual void StopMusic(int songId)
        {
            StopMusic();
        }

        public virtual void StopMusic(float fadeOutSeconds)
        {
        }

        public virtual void StopAllMusic()
        {
            StopMusic();
        }

        public virtual void PauseMusic()
        {
        }

        public virtual void PauseMusic(int songId)
        {
            PauseMusic();
        }

        public virtual void PauseAllMusic()
        {
            PauseMusic();
        }

        public virtual void ResumeMusic()
        {
        }

        public virtual void ResumeMusic(int songId)
        {
            ResumeMusic();
        }

        public virtual void ResumeAllMusic()
        {
            ResumeMusic();
        }

        public virtual void FadeIn(int songId, int offset, double speed, bool loop)
        {
        }

        public virtual void FadeOut(int songId, bool stopSong, double speed)
        {
        }

        public virtual void FadeOutAll(bool stopSong, double speed)
        {
        }

        public virtual void UnloadMusic(int songId)
        {
        }

        public virtual void UnloadAllMusic()
        {
        }

        public virtual void SetDefaultFadeOut(float fadeOutSeconds)
        {
            this.DefaultFadeOutSeconds = fadeOutSeconds;
        }

        public virtual void SetDefaultFadeIn(float fadeInSeconds)
        {
            this.DefaultFadeInSeconds = fadeInSeconds;
        }

        public virtual bool IsPlaying(int songId)
        {
            return false;
        }

        public virtual bool IsPausing(int songId)
        {
            return false;
        }

        public virtual bool HasMusic(int songId)
        {
            return false;
        }

        public virtual bool IsStream(int songId)
        {
            return false;
        }

        public virtual uint GetMusicOrder(int songId)
        {
            return uint.MaxValue;
        }

        public virtual double GetMusicPositionSeconds(int songId)
        {
            return 0.0;
        }

        public virtual double GetMusicDurationSeconds(int songId)
        {
            return 0.0;
        }

        public virtual bool CanSeekMusic(int songId) => false;
        public virtual bool SeekMusic(int mainSongId, double seconds, int drumsSongId = -1, int hihatsSongId = -1)
        {
            return false;
        }

        public virtual int GetMusicBPM(int songId)
        {
            return 0;
        }

        public virtual void SetMusicBPM(int songId, int bpm)
        {
        }

        public virtual int GetMusicSpeed(int songId)
        {
            return 0;
        }

        public virtual void SetMusicSpeed(int songId, int speed)
        {
        }

        public virtual void SetMusicTrackVolume(int songId, int track, float volume)
        {
        }

        public virtual void PlayMusicFromOrder(int songId, int orderOffset, double volume, bool loop)
        {
            PlayMusic(songId, loop);
            SetSongVolume(songId, volume);
        }

        public virtual void SetMusicOrderPosition(int songId, int order)
        {
        }

        public virtual void SetMusicDecodePosition(int songId, int position)
        {
        }

        public virtual void SetVolume(double volume)
        {
        }

        public virtual void SetSongVolume(int songId, double volume)
        {
        }

        public virtual void SetSongMaxVolume(int songId, double maxVolume)
        {
        }

        public virtual void SetMusicAmplify(int songId, double amp)
        {
        }

        public virtual void Update()
        {
        }

        /// <summary>Commits a complete group of playback controls without advancing fades.</summary>
        public virtual void CommitChanges()
        {
        }

        public virtual int GetFreeMusicId()
        {
            return -1;
        }
    }
}
