using System;

namespace WindEngine
{
    public abstract class MusicPlayback : IPcmSource, IDisposable
    {
        public const int StereoChannels = 2;
        private readonly Func<double> globalVolumeProvider;
        protected MusicPlayback(int songId, Func<double> globalVolumeProvider, int outputSampleRate)
        {
            SongId = songId;
            this.globalVolumeProvider = globalVolumeProvider;
            OutputSampleRate = outputSampleRate;
        }

        public int SongId { get; }
        protected int OutputSampleRate { get; }
        public double Volume { get; private set; }
        public double VolumeAdd { get; set; }
        public double VolumeCap { get; private set; } = 1.0;
        public bool StopOnFade { get; set; }
        public bool IsPlaying { get; protected set; }
        public bool IsPaused { get; protected set; }
        public bool Loop { get; protected set; }
        public bool IsActive => IsPlaying && !IsPaused;
        public abstract bool IsStream { get; }

        public virtual void Play(int offset, bool loop)
        {
            Loop = loop;
            StopOnFade = !loop;
            Volume = VolumeCap;
            VolumeAdd = 0.0;
            IsPlaying = true;
            IsPaused = false;
            SeekForPlay(offset);
        }

        public virtual void PlayFromOrder(int order, bool loop)
        {
            Play(order, loop);
        }

        public virtual void Stop()
        {
            IsPlaying = false;
            IsPaused = false;
            Volume = 0.0;
            VolumeAdd = 0.0;
        }

        public void Pause()
        {
            if (IsPlaying)
            {
                IsPaused = true;
            }
        }

        public void Resume()
        {
            if (IsPlaying)
            {
                IsPaused = false;
            }
        }

        public void SetVolume(double volume)
        {
            Volume = Math.Min(Math.Clamp(volume, 0.0, 1.0), VolumeCap);
            VolumeAdd = 0.0;
        }

        public void SetMaxVolume(double maxVolume)
        {
            VolumeCap = Math.Clamp(maxVolume, 0.0, 1.0);
            Volume = Math.Min(Volume, VolumeCap);
        }

        public void UpdateFade()
        {
            if (VolumeAdd == 0.0)
            {
                return;
            }

            Volume += VolumeAdd;
            if (Volume > VolumeCap)
            {
                Volume = VolumeCap;
                VolumeAdd = 0.0;
            }
            else if (Volume < 0.0)
            {
                Volume = 0.0;
                VolumeAdd = 0.0;
                if (StopOnFade)
                {
                    Stop();
                }
            }
        }

        public abstract void MixInto(float[] destination, int frameCount);
        public abstract void Dispose();
        public virtual (int Order, int Row)? TrackerPosition => null;

        public virtual uint GetMusicOrder()
        {
            return uint.MaxValue;
        }

        public virtual double GetPositionSeconds()
        {
            return 0.0;
        }

        public virtual double GetDurationSeconds()
        {
            return 0.0;
        }

        public virtual bool SetPositionSeconds(double seconds) => false;
        public virtual int GetMusicBpm()
        {
            return 0;
        }

        public virtual void SetMusicBpm(int bpm)
        {
        }

        public virtual int GetMusicSpeed()
        {
            return 0;
        }

        public virtual void SetMusicSpeed(int speed)
        {
        }

        public virtual void SetTrackVolume(int track, float volume)
        {
        }

        public virtual void SetOrderPosition(int order)
        {
        }

        public virtual void SetDecodePosition(int position)
        {
        }

        public virtual void SetAmplify(double amp)
        {
        }

        protected float CurrentGain()
        {
            return (float)(Math.Clamp(Volume, 0.0, VolumeCap) * Math.Clamp(this.globalVolumeProvider(), 0.0, 1.0));
        }

        protected abstract void SeekForPlay(int offset);
    }
}
