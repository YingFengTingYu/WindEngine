using System;
using System.Collections.Generic;

namespace WindEngine
{
    public sealed class SoftwareAudioVoiceFactory : IAudioVoiceFactory
    {
        private readonly IAudioDevice audioDevice;
        private readonly bool pumpOnUpdate;
        internal ReusableSoundMixer Reusable { get; }
        public SoftwareAudioVoiceFactory(IAudioDevice audioDevice, int maxActiveVoices = SoundManager.MaxActiveSoundInstances, bool pumpOnUpdate = false)
        {
            this.audioDevice = audioDevice ?? throw new ArgumentNullException(nameof(audioDevice));
            if (audioDevice.MixFormat.ChannelCount != 2)
            {
                throw new ArgumentException("The software voice mixer requires stereo output.", nameof(audioDevice));
            }

            if (maxActiveVoices <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxActiveVoices));
            }

            MaxActiveVoices = maxActiveVoices;
            Reusable = new(audioDevice, maxActiveVoices);
            this.pumpOnUpdate = pumpOnUpdate;
        }

        public int MaxActiveVoices { get; }

        public IAudioBuffer CreateBuffer(ReadOnlyMemory<byte> data)
        {
            return OggPcmDecoder.IsOgg(data.Span) ? OggPcmDecoder.DecodeNative(data) : WavPcmDecoder.DecodeNative(data);
        }

        public AudioVoice CreateVoice(uint soundId, IAudioBuffer buffer, Func<double> masterVolumeProvider)
        {
            if (buffer is not Pcm16SoundBuffer pcmBuffer)
            {
                throw new ArgumentException("The software voice factory requires a PCM sound buffer.", nameof(buffer));
            }

            if (!Reusable.TryReserveLegacy()) return null;
            try
            {
                SoftwareAudioVoice voice = new(soundId, pcmBuffer, this.audioDevice.MixFormat.SampleRate, masterVolumeProvider, Reusable);
                this.audioDevice.RegisterSource(voice, AudioBus.SoundEffects);
                return voice;
            }
            catch
            {
                Reusable.ReleaseLegacy();
                throw;
            }
        }

        public void DestroyVoice(AudioVoice voice)
        {
            if (voice is not SoftwareAudioVoice softwareVoice)
            {
                throw new ArgumentException("The voice was not created by this factory.", nameof(voice));
            }

            this.audioDevice.UnregisterSource(softwareVoice, AudioBus.SoundEffects);
            softwareVoice.Release();
        }

        public void StopAllVoices(IReadOnlyCollection<AudioVoice> voices)
        {
            foreach (AudioVoice voice in voices)
            {
                if (voice is SoftwareAudioVoice softwareVoice)
                {
                    bool autoRelease = softwareVoice.AutoRelease;
                    softwareVoice.Stop();
                    softwareVoice.AutoRelease = autoRelease;
                }
                else
                {
                    voice.Stop();
                }
            }
        }

        public bool IsStoppingVoice(AudioVoice voice)
        {
            return false;
        }

        public void Reset()
        {
            Reusable.Reset();
        }

        public void Update()
        {
            Reusable.ReclaimFinished();
            if (this.pumpOnUpdate)
            {
                this.audioDevice.PumpAudio();
            }
        }

        public void Flush()
        {
            this.audioDevice.FlushAudio();
        }
    }

    internal sealed class SoftwareAudioVoice : AudioVoice, IPcmSource
    {
        private readonly Pcm16SoundBuffer buffer;
        private readonly double sourceFramesPerOutputFrame;
        private readonly Func<double> masterVolumeProvider;
        private ReusableSoundMixer legacyReservation;
        internal bool AutoRelease;
        private bool didPlay;
        private bool looping;
        private bool playing;
        private volatile bool paused;
        private bool released;
        private double position;
        private float basePan;
        private float baseVolume = 1f;
        private float pan;
        private SpatialMix spatial;
        private float pitch = 1f;
        private float volume = 1f;
        public SoftwareAudioVoice(uint soundId, Pcm16SoundBuffer buffer, int outputSampleRate, Func<double> masterVolumeProvider, ReusableSoundMixer legacyReservation = null)
        {
            SoundId = soundId;
            this.buffer = buffer;
            this.sourceFramesPerOutputFrame = buffer.Format.SampleRate / (double)outputSampleRate;
            this.masterVolumeProvider = masterVolumeProvider;
            this.legacyReservation = legacyReservation;
        }

        public override uint SoundId { get; }
        public override IAudioBuffer Buffer => this.buffer;
        public override bool IsLooping => this.looping;
        public bool IsActive => this.playing && !this.released && !paused;
        public override bool IsPaused => playing && paused;
        public override void Pause() { if (playing) paused = true; }
        public override void Resume() => paused = false;

        public override void Release()
        {
            Stop();
            this.released = true;
            System.Threading.Interlocked.Exchange(ref this.legacyReservation, null)?.ReleaseLegacy();
        }

        public override void SetBaseVolume(double baseVolume)
        {
            this.baseVolume = (float)Math.Clamp(baseVolume, 0.0, 1.0);
        }

        public override void SetBasePan(int basePan)
        {
            this.basePan = Math.Clamp(basePan / 100f, -1f, 1f);
        }

        public override void AdjustPitch(double numSteps)
        {
            this.pitch = SoundPitch.GetPlaybackRate(numSteps, this.buffer.SourceSampleRate);
        }

        public override void SetVolume(double volume)
        {
            // Foley 的音乐音量补偿可能大于 1，需与主音量相乘后再混音。
            this.volume = (float)Math.Max(volume, 0.0);
        }

        public override void SetPan(int position)
        {
            this.pan = Math.Clamp(position / 10000f, -1f, 1f);
        }

        public override void Apply3D(in AudioListener listener, in AudioEmitter emitter)
        {
            if (this.buffer.Format.ChannelCount != 1)
            {
                throw new InvalidOperationException("A point sound requires a mono clip.");
            }
            Volatile.Write(ref this.spatial, SpatialMix.Calculate(listener, emitter));
        }

        public override void Clear3D() => Volatile.Write(ref this.spatial, null);

        public override bool Play(bool looping)
        {
            return Play(looping, false);
        }

        public override bool Play(bool looping, bool autoRelease)
        {
            if (this.released || this.buffer.FrameCount == 0)
            {
                return false;
            }

            this.looping = looping;
            this.AutoRelease = autoRelease;
            this.didPlay = true;
            paused = false;
            this.position = 0.0;
            this.playing = true;
            return true;
        }

        public override void Stop()
        {
            this.playing = false;
            paused = false;
            this.position = 0.0;
            this.AutoRelease = false;
        }

        public override int GetSoundPosition()
        {
            double framePosition = this.looping && this.buffer.FrameCount > 0 ? this.position % this.buffer.FrameCount : Math.Min(this.position, this.buffer.FrameCount);
            return checked((int)framePosition * this.buffer.Format.ChannelCount * sizeof(short));
        }

        public override void SetSoundPosition(int position)
        {
            if (!this.released)
            {
                int frameSize = this.buffer.Format.ChannelCount * sizeof(short);
                this.position = Math.Clamp(position / frameSize, 0, this.buffer.FrameCount);
            }
        }

        public override bool IsPlaying()
        {
            return IsActive;
        }

        public override bool IsDormant()
        {
            return this.didPlay && !this.playing;
        }

        public override double GetVolume()
        {
            return this.volume;
        }

        public override bool IsReleased()
        {
            if (!this.released && this.AutoRelease && IsDormant())
            {
                Release();
            }

            return this.released;
        }

        public override void RefreshState()
        {
        }

        internal void FinishAtBufferEnd()
        {
            if (!this.looping && this.position >= this.buffer.FrameCount) this.playing = false;
        }

        public void MixInto(float[] destination, int frameCount)
        {
            if (!IsActive)
            {
                return;
            }

            SpatialMix spatial = Volatile.Read(ref this.spatial);
            float gain = this.baseVolume * this.volume * (float)this.masterVolumeProvider() * (spatial?.Gain ?? 1f);
            float combinedPan = Math.Clamp(this.basePan + this.pan + (spatial?.Pan ?? 0f), -1f, 1f);
            float leftScale = gain * (combinedPan <= 0f ? 1f : 1f - combinedPan) / 32768f;
            float rightScale = gain * (combinedPan >= 0f ? 1f : 1f + combinedPan) / 32768f;
            ReadOnlySpan<short> samples = this.buffer.Samples;
            int sourceFrames = this.buffer.FrameCount;
            int channelCount = this.buffer.Format.ChannelCount;
            int rightChannel = channelCount - 1;
            double step = this.sourceFramesPerOutputFrame * this.pitch * (spatial?.Rate ?? 1f);
            bool audible = gain > 0f;
            if (step == 1.0 && this.position == Math.Truncate(this.position))
            {
                MixAtNormalPitch(destination, frameCount, samples, sourceFrames, channelCount, leftScale, rightScale, audible);
                return;
            }

            for (int frame = 0; frame < frameCount; frame++)
            {
                if (this.position >= sourceFrames)
                {
                    if (this.looping)
                    {
                        this.position %= sourceFrames;
                    }
                    else
                    {
                        this.playing = false;
                        break;
                    }
                }

                if (audible)
                {
                    int sourceFrame = Math.Min(sourceFrames - 1, (int)this.position);
                    int nextFrame = this.looping && sourceFrame == sourceFrames - 1 ? 0 : Math.Min(sourceFrames - 1, sourceFrame + 1);
                    float fraction = (float)(this.position - sourceFrame);
                    int destinationIndex = frame * 2;
                    int sourceIndex = sourceFrame * channelCount;
                    int nextIndex = nextFrame * channelCount;
                    float leftSample = samples[sourceIndex] + (samples[nextIndex] - samples[sourceIndex]) * fraction;
                    float rightSample = rightChannel == 0 ? leftSample : samples[sourceIndex + rightChannel] + (samples[nextIndex + rightChannel] - samples[sourceIndex + rightChannel]) * fraction;
                    destination[destinationIndex] += leftSample * leftScale;
                    destination[destinationIndex + 1] += rightSample * rightScale;
                }

                this.position += step;
            }
        }

        private void MixAtNormalPitch(float[] destination, int frameCount, ReadOnlySpan<short> samples, int sourceFrames, int channelCount, float leftScale, float rightScale, bool audible)
        {
            int sourceFrame = (int)this.position;
            int destinationFrame = 0;
            while (destinationFrame < frameCount)
            {
                if (sourceFrame >= sourceFrames)
                {
                    if (!this.looping)
                    {
                        this.playing = false;
                        break;
                    }

                    sourceFrame %= sourceFrames;
                }

                int chunkFrames = Math.Min(frameCount - destinationFrame, sourceFrames - sourceFrame);
                if (audible)
                {
                    int sourceIndex = sourceFrame * channelCount;
                    int destinationIndex = destinationFrame * 2;
                    int rightChannel = channelCount - 1;
                    int sourceEnd = sourceIndex + chunkFrames * channelCount;
                    while (sourceIndex < sourceEnd)
                    {
                        destination[destinationIndex] += samples[sourceIndex] * leftScale;
                        destination[destinationIndex + 1] += samples[sourceIndex + rightChannel] * rightScale;
                        sourceIndex += channelCount;
                        destinationIndex += 2;
                    }
                }

                sourceFrame += chunkFrames;
                destinationFrame += chunkFrames;
            }

            this.position = sourceFrame;
        }
    }
}
