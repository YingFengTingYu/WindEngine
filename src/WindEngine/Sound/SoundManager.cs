using System;

namespace WindEngine
{
    public abstract class SoundManager
    {
        public const int MaxActiveSoundInstances = 32;
        protected static bool CanAllocateSoundInstance(int activeSoundCount)
        {
            return activeSoundCount < MaxActiveSoundInstances;
        }

        public abstract void Release();
        public abstract void Enable(bool enable);
        public abstract bool Initialized();
        public abstract bool LoadSound(uint sfxID, ReadOnlyMemory<byte> data);
        public abstract void ReleaseSound(uint sfxID);
        public abstract void SetVolume(double volume);
        public abstract bool SetBaseVolume(uint sfxID, double baseVolume);
        public abstract bool SetBasePan(uint sfxID, int basePan);
        public abstract SoundInstance GetSoundInstance(uint sfxID);
        public abstract void ReleaseSounds();
        public abstract void ReleaseChannels();
        public abstract double GetMasterVolume();
        public abstract void SetMasterVolume(double volume);
        public abstract void Flush();
        public abstract void StopAllSounds();
        public abstract int GetFreeSoundId();
        public abstract int GetNumSounds();
        public abstract void Update();
    }
}
