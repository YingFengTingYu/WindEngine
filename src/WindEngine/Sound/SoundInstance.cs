namespace WindEngine
{
    public abstract class SoundInstance : IAudioVoice
    {
        public abstract void Release();
        public abstract void SetBaseVolume(double baseVolume);
        public abstract void SetBasePan(int basePan);
        public abstract void AdjustPitch(double numSteps);
        public abstract void SetVolume(double volume);
        public abstract void SetPan(int position);
        /// <summary>从头播放，并由调用方持有实例，直到显式释放。</summary>
        public abstract bool Play(bool looping);
        /// <summary>指定播放结束后是否自动释放；显式 Stop 会取消自动释放。</summary>
        public abstract bool Play(bool looping, bool autoRelease);
        public abstract void Stop();
        /// <summary>返回解码后 PCM 缓冲区中的播放字节偏移；无音频后端返回 0。</summary>
        public virtual int GetSoundPosition()
        {
            return 0;
        }

        /// <summary>设置解码后 PCM 缓冲区中的播放字节偏移，按完整采样帧对齐。</summary>
        public virtual void SetSoundPosition(int position)
        {
        }

        public abstract bool IsPlaying();
        public abstract bool IsDormant();
        public abstract double GetVolume();
        public abstract bool IsReleased();
    }
}
