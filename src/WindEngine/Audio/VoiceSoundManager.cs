using System;
using System.Collections.Generic;

namespace WindEngine
{
    public sealed class VoiceSoundManager : SoundManager
    {
        private const int MaxSounds = 2048;
        private readonly IAudioBuffer[] sounds = new IAudioBuffer[MaxSounds];
        private readonly double[] baseVolumes = new double[MaxSounds];
        private readonly int[] basePans = new int[MaxSounds];
        private readonly List<AudioVoice> voices = [];
        private readonly HashSet<IAudioBuffer> buffersPendingRelease = [];
        private readonly IAudioVoiceFactory voiceFactory;
        private readonly SoftwareAudioVoiceFactory softwareFactory;
        private readonly Func<double> readMasterVolume;
        private bool enabled;
        private double masterVolume = 0.65;
        public VoiceSoundManager(IAudioVoiceFactory voiceFactory)
        {
            this.voiceFactory = voiceFactory ?? throw new ArgumentNullException(nameof(voiceFactory));
            this.softwareFactory = voiceFactory as SoftwareAudioVoiceFactory;
            this.readMasterVolume = GetMasterVolume;
            if (voiceFactory.MaxActiveVoices <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(voiceFactory));
            }

            Array.Fill(this.baseVolumes, 1.0);
        }

        public override void Release()
        {
            ReleaseSounds();
            this.voiceFactory.Flush();
        }

        public override void Enable(bool enable)
        {
            this.enabled = enable;
        }

        public override bool Initialized()
        {
            return true;
        }

        public override bool LoadSound(uint sfxID, ReadOnlyMemory<byte> data)
        {
            if (sfxID >= MaxSounds)
            {
                return false;
            }

            ReleaseSound(sfxID);
            this.sounds[sfxID] = this.voiceFactory.CreateBuffer(data);
            return this.sounds[sfxID] != null;
        }

        public override void ReleaseSound(uint sfxID)
        {
            if (sfxID >= MaxSounds)
            {
                return;
            }

            IAudioBuffer sound = this.sounds[sfxID];
            if (sound != null) this.softwareFactory?.Reusable.ReleaseSound(sfxID);
            for (int i = this.voices.Count - 1; i >= 0; i--)
            {
                AudioVoice voice = this.voices[i];
                if (voice.SoundId == sfxID && voice.IsLooping && !this.voiceFactory.IsStoppingVoice(voice))
                {
                    this.voiceFactory.DestroyVoice(voice);
                    this.voices.RemoveAt(i);
                }
            }

            if (sound != null)
            {
                if (IsBufferInUse(sound))
                {
                    this.buffersPendingRelease.Add(sound);
                }
                else
                {
                    sound.Dispose();
                }
            }

            this.sounds[sfxID] = null;
            this.baseVolumes[sfxID] = 1.0;
            this.basePans[sfxID] = 0;
        }

        public override void SetVolume(double volume)
        {
            SetMasterVolume(volume);
        }

        public override bool SetBaseVolume(uint sfxID, double baseVolume)
        {
            if (sfxID >= MaxSounds || baseVolume < 0.0 || baseVolume > 1.0)
            {
                return false;
            }

            this.baseVolumes[sfxID] = baseVolume;
            this.softwareFactory?.Reusable.SetBaseVolume(sfxID, baseVolume);
            foreach (AudioVoice voice in this.voices)
            {
                if (voice.SoundId == sfxID)
                {
                    voice.SetBaseVolume(baseVolume);
                }
            }

            return true;
        }

        public override bool SetBasePan(uint sfxID, int basePan)
        {
            if (sfxID >= MaxSounds || basePan < -100 || basePan > 100)
            {
                return false;
            }

            this.basePans[sfxID] = basePan;
            this.softwareFactory?.Reusable.SetBasePan(sfxID, basePan);
            foreach (AudioVoice voice in this.voices)
            {
                if (voice.SoundId == sfxID)
                {
                    voice.SetBasePan(basePan);
                }
            }

            return true;
        }

        public override SoundInstance GetSoundInstance(uint sfxID)
        {
            if (!this.enabled || sfxID >= MaxSounds || this.sounds[sfxID] == null)
            {
                return null;
            }

            Update();
            if (this.voices.Count >= this.voiceFactory.MaxActiveVoices)
            {
                return null;
            }

            AudioVoice voice = this.voiceFactory.CreateVoice(sfxID, this.sounds[sfxID], this.readMasterVolume);
            if (voice == null)
            {
                return null;
            }

            voice.SetBaseVolume(this.baseVolumes[sfxID]);
            voice.SetBasePan(this.basePans[sfxID]);
            this.voices.Add(voice);
            return voice;
        }

        internal SoundInstance CreateReusableInstance(uint id) =>
            this.enabled && id < MaxSounds && this.sounds[id] is Pcm16SoundBuffer buffer
                ? this.softwareFactory?.Reusable.Prepare(id, buffer, this.readMasterVolume, this.baseVolumes[id], this.basePans[id])
                : null;

        public override void ReleaseSounds()
        {
            ReleaseChannels();
            for (int i = 0; i < this.sounds.Length; i++)
            {
                this.sounds[i]?.Dispose();
                this.sounds[i] = null;
            }

            foreach (IAudioBuffer buffer in this.buffersPendingRelease)
            {
                buffer.Dispose();
            }

            this.buffersPendingRelease.Clear();
            Array.Fill(this.baseVolumes, 1.0);
            Array.Clear(this.basePans);
        }

        public override void ReleaseChannels()
        {
            foreach (AudioVoice voice in this.voices)
            {
                this.voiceFactory.DestroyVoice(voice);
            }

            this.voices.Clear();
            this.voiceFactory.Reset();
            DisposeUnusedPendingBuffers();
        }

        public override double GetMasterVolume()
        {
            return System.Threading.Volatile.Read(ref this.masterVolume);
        }

        public override void SetMasterVolume(double volume)
        {
            System.Threading.Volatile.Write(ref this.masterVolume, Math.Clamp(volume, 0.0, 1.0) * 0.65);
            foreach (AudioVoice voice in this.voices)
            {
                voice.RefreshState();
            }
        }

        public override void Flush()
        {
            this.voiceFactory.Flush();
        }

        public override void StopAllSounds()
        {
            Update();
            this.softwareFactory?.Reusable.StopAll();
            if (this.voices.Count > 0) this.voiceFactory.StopAllVoices(this.voices);
        }

        public override int GetFreeSoundId()
        {
            for (int i = 0; i < MaxSounds; i++)
            {
                if (this.sounds[i] == null)
                {
                    return i;
                }
            }

            return -1;
        }

        public override int GetNumSounds()
        {
            int count = 0;
            for (int i = 0; i < MaxSounds; i++)
            {
                if (this.sounds[i] != null)
                {
                    count++;
                }
            }

            return count;
        }

        public override void Update()
        {
            this.voiceFactory.Update();
            for (int i = this.voices.Count - 1; i >= 0; i--)
            {
                AudioVoice voice = this.voices[i];
                if (voice.IsReleased())
                {
                    this.voiceFactory.DestroyVoice(voice);
                    this.voices.RemoveAt(i);
                }
            }

            DisposeUnusedPendingBuffers();
        }

        private bool IsBufferInUse(IAudioBuffer buffer)
        {
            foreach (AudioVoice voice in this.voices)
            {
                if (ReferenceEquals(voice.Buffer, buffer))
                {
                    return true;
                }
            }

            return false;
        }

        private void DisposeUnusedPendingBuffers()
        {
            foreach (IAudioBuffer buffer in this.buffersPendingRelease)
            {
                if (!IsBufferInUse(buffer))
                {
                    buffer.Dispose();
                    this.buffersPendingRelease.Remove(buffer);
                }
            }
        }
    }
}
