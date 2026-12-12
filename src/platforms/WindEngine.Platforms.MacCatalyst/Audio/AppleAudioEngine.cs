using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
namespace WindEngine.Platforms.MacCatalyst.Audio
{
    using AudioToolbox;
    using AudioUnit;
    using AVFoundation;
    using Foundation;
    using WindEngine;
    using System.Diagnostics;
    using System.Runtime.InteropServices;

    internal unsafe sealed class AppleAudioEngine : IAudioDevice, IDisposable
    {
        private const int DefaultSampleRate = 44100;
        public const int Channels = 2;
        private const int MusicPumpBlockFrames = 2048;
        private readonly object engineStateSync = new();
        private readonly int sampleRate;
        private readonly int musicTargetQueuedFrames;
        private readonly int musicBufferPoolCapacity;
        private readonly int musicTransitionFrames;
        private readonly object musicSync = new();
        private readonly object musicQueueSync = new();
        private readonly bool supportsThreads;
        private readonly AutoResetEvent? musicPumpRequested;
        private readonly List<IPcmSource> sources = [];
        private readonly PcmSourceSet soundSources = new();
        private readonly HashSet<ScheduledMusicBlock> scheduledMusicBlocks = [];
        private readonly Stack<AVAudioPcmBuffer> musicBufferPool = [];
        private readonly AVAudioEngine engine;
        private readonly AVAudioPlayerNode musicPlayer;
        private readonly AVAudioMixerNode musicMixer;
        private readonly AUParameter? musicMixerVolumeParameter;
        private readonly AVAudioSourceNode soundSourceNode;
        private readonly AVAudioMixerNode soundMixer;
        private readonly AVAudioFormat musicFormat;
        private readonly AVAudioFormat soundFormat;
        private readonly AudioOutputLimiter musicLimiter;
        private readonly AudioOutputLimiter soundLimiter;
        private float[] musicPumpBuffer = [];
        // AVAudioEngine can request a larger render quantum after an output route change.
        // Keep the realtime callback allocation-free for normal device quanta.
        private float[] soundMixBuffer = new float[4096 * Channels];
        private int scheduledMusicFrames;
        private uint musicGeneration;
        private long musicTransitionStopTimestamp;
        private Thread? musicPumpThread;
        private bool musicTransitionPending;
        private bool musicFadeInPending;
        private volatile bool musicPumpDeferredAfterDiscard;
        private volatile bool suspendedForBackground;
        private volatile bool disposed;
        public AppleAudioEngine()
        {
            sampleRate = GetSessionSampleRate();
            musicTargetQueuedFrames = sampleRate / 4;
            musicBufferPoolCapacity = (musicTargetQueuedFrames + MusicPumpBlockFrames - 1) / MusicPumpBlockFrames + 1;
            musicTransitionFrames = sampleRate / 100;
            musicLimiter = new AudioOutputLimiter(sampleRate);
            soundLimiter = new AudioOutputLimiter(sampleRate);
            supportsThreads = true;
            if (supportsThreads)
            {
                musicPumpRequested = new AutoResetEvent(false);
            }

            engine = new AVAudioEngine();
            musicFormat = new AVAudioFormat(AVAudioCommonFormat.PCMFloat32, sampleRate, Channels, false);
            soundFormat = new AVAudioFormat(AVAudioCommonFormat.PCMFloat32, sampleRate, Channels, false);
            musicPlayer = new AVAudioPlayerNode();
            musicMixer = new AVAudioMixerNode();
            soundSourceNode = new AVAudioSourceNode(soundFormat, RenderSoundAudio);
            soundMixer = new AVAudioMixerNode();
            engine.AttachNode(musicPlayer);
            engine.AttachNode(musicMixer);
            engine.AttachNode(soundSourceNode);
            engine.AttachNode(soundMixer);
            engine.Connect(musicPlayer, musicMixer, musicFormat);
            engine.Connect(musicMixer, engine.MainMixerNode, musicFormat);
            engine.Connect(soundSourceNode, soundMixer, soundFormat);
            engine.Connect(soundMixer, engine.MainMixerNode, soundFormat);
            musicMixerVolumeParameter = musicMixer.AUAudioUnit.ParameterTree?.GetParameter((uint)AudioUnitParameterType.MultiChannelMixerVolume, (uint)AudioUnitScopeType.Output, 0);
            musicPlayer.PrepareWithFrameCount(MusicPumpBlockFrames);
            engine.Prepare();
        }

        public WindEngine.Audio.Devices.AudioFormat MixFormat => new(sampleRate, Channels);

        public bool ReconfigureForRouteChange()
        {
            lock (engineStateSync)
            {
                // Many output changes keep the engine running. Leave its player queue
                // and volume ramps intact instead of introducing a stop/reset gap.
                if (disposed || engine.Running)
                {
                    return false;
                }

                StopScheduledMusic();
                // The system has already stopped the engine. Start updates the main
                // mixer's output format; a second Stop/Reset/Prepare is unnecessary.
                // Restore the volume in case the interrupted queue was fading out.
                musicMixer.OutputVolume = 1f;
                musicFadeInPending = false;
                musicPumpDeferredAfterDiscard = false;
                Start();
                return true;
            }
        }

        public void Start()
        {
            lock (engineStateSync)
            {
                if (disposed)
                {
                    return;
                }

                if (!engine.Running && !engine.StartAndReturnError(out NSError error))
                {
                    throw new InvalidOperationException("AVAudioEngine failed to start: " + error.LocalizedDescription);
                }

                suspendedForBackground = false;
            }

            lock (musicQueueSync)
            {
                if (supportsThreads && musicPumpThread == null && !disposed)
                {
                    musicPumpThread = new Thread(MusicPumpLoop)
                    {
                        IsBackground = true,
                        Name = "WindEngine Apple Music Pump"
                    };
                    try
                    {
                        musicPumpThread.Priority = ThreadPriority.AboveNormal;
                    }
                    catch (PlatformNotSupportedException)
                    {
                    }

                    musicPumpThread.Start();
                }
            }

            PumpAudio();
        }

        public void SuspendForBackground()
        {
            lock (engineStateSync)
            {
                if (disposed || suspendedForBackground)
                {
                    return;
                }

                suspendedForBackground = true;
                engine.Pause();
            }
        }

        public void ResumeFromBackground()
        {
            Start();
        }

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.SoundEffects)
            {
                soundSources.Add(source);
                return;
            }

            if (bus != AudioBus.Music)
            {
                throw new ArgumentOutOfRangeException(nameof(bus));
            }

            lock (musicSync)
            {
                sources.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.SoundEffects)
            {
                soundSources.Remove(source);
                return;
            }

            if (bus != AudioBus.Music)
            {
                throw new ArgumentOutOfRangeException(nameof(bus));
            }

            lock (musicSync)
            {
                sources.Remove(source);
            }

            ClearQueuedMusic();
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.SoundEffects)
            {
                soundSources.WithLock(action);
                return;
            }

            if (bus != AudioBus.Music)
            {
                throw new ArgumentOutOfRangeException(nameof(bus));
            }

            lock (musicSync)
            {
                action();
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.SoundEffects)
            {
                return soundSources.TryWithLock(action);
            }

            if (bus != AudioBus.Music)
            {
                throw new ArgumentOutOfRangeException(nameof(bus));
            }

            if (!Monitor.TryEnter(musicSync))
            {
                return false;
            }

            try
            {
                action();
                return true;
            }
            finally
            {
                Monitor.Exit(musicSync);
            }
        }

        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                ClearQueuedMusic();
            }
            else if (bus != AudioBus.SoundEffects)
            {
                throw new ArgumentOutOfRangeException(nameof(bus));
            }
        }

        public void PumpAudio()
        {
            musicPumpDeferredAfterDiscard = false;
            if (supportsThreads)
            {
                RequestMusicPump();
                return;
            }

            try
            {
                while (!disposed && PumpNextMusicBlock())
                {
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine("Apple music pump failed: " + ex.Message);
            }
        }

        public void RequestMusicPump()
        {
            if (!disposed && !suspendedForBackground)
            {
                _ = musicPumpRequested?.Set();
            }
        }

        private bool PumpNextMusicBlock()
        {
            if (suspendedForBackground)
            {
                return false;
            }

            CompleteMusicTransitionIfReady();
            if (musicPumpDeferredAfterDiscard)
            {
                return false;
            }

            int framesNeeded;
            uint generation;
            lock (engineStateSync)
            {
                if (disposed || suspendedForBackground || !engine.Running)
                {
                    return false;
                }

                lock (musicQueueSync)
                {
                    if (musicTransitionPending)
                    {
                        return false;
                    }

                    generation = musicGeneration;
                    framesNeeded = musicTargetQueuedFrames - scheduledMusicFrames;
                }
            }

            if (framesNeeded <= 0)
            {
                return false;
            }

            int frameCount = Math.Min(MusicPumpBlockFrames, framesNeeded);
            if (!RenderMusicPcm(frameCount) || !ScheduleMusicPcm(musicPumpBuffer, frameCount, generation))
            {
                return false;
            }

            lock (musicQueueSync)
            {
                return !musicTransitionPending && scheduledMusicFrames < musicTargetQueuedFrames;
            }
        }

        private void MusicPumpLoop()
        {
            while (true)
            {
                musicPumpRequested!.WaitOne(GetMusicPumpWaitTimeoutMilliseconds());
                if (disposed)
                {
                    return;
                }

                try
                {
                    while (!disposed && PumpNextMusicBlock())
                    {
                        Thread.Yield();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine("Apple music pump failed: " + ex.Message);
                }
            }
        }

        public void ClearQueuedMusic()
        {
            lock (engineStateSync)
            {
                musicPumpDeferredAfterDiscard = true;
                bool shouldFadeOut;
                lock (musicQueueSync)
                {
                    if (disposed)
                    {
                        return;
                    }

                    musicFadeInPending = true;
                    shouldFadeOut = scheduledMusicFrames > 0 && musicPlayer.Playing;
                    if (shouldFadeOut && !musicTransitionPending)
                    {
                        musicTransitionPending = true;
                        musicTransitionStopTimestamp = Stopwatch.GetTimestamp() + (long)Math.Ceiling(musicTransitionFrames * (double)Stopwatch.Frequency / sampleRate);
                    }
                }

                if (shouldFadeOut)
                {
                    ScheduleMusicBusVolume(0f);
                    RequestMusicPump();
                    return;
                }

                StopScheduledMusic();
                musicMixer.OutputVolume = 0f;
                RequestMusicPump();
            }
        }

        public void Dispose()
        {
            lock (engineStateSync)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
            }

            // Never join while holding the lock needed by the music pump.
            _ = musicPumpRequested?.Set();
            musicPumpThread?.Join();
            musicPumpThread = null;
            engine.Stop();
            StopScheduledMusic();
            lock (musicQueueSync)
            {
                while (musicBufferPool.TryPop(out AVAudioPcmBuffer? buffer))
                {
                    buffer.Dispose();
                }
            }

            musicPlayer.Dispose();
            musicMixer.Dispose();
            soundSourceNode.Dispose();
            soundMixer.Dispose();
            soundFormat.Dispose();
            musicFormat.Dispose();
            engine.Dispose();
            musicPumpRequested?.Dispose();
            musicPumpBuffer = [];
            soundMixBuffer = [];
        }

        private int RenderSoundAudio(ref bool isSilence, ref AudioTimeStamp timestamp, uint frameCount, AudioBuffers outputData)
        {
            int frames = checked((int)frameCount);
            int sampleCount = frames * Channels;
            if (soundMixBuffer.Length < sampleCount)
            {
                // Never allocate on the realtime render thread. A route with an
                // unexpectedly large quantum is rendered as silence until the next
                // route reconfiguration has rebuilt the engine.
                isSilence = true;
                for (int i = 0; i < outputData.Count; i++)
                {
                    AudioBuffer buffer = outputData[i];
                    new Span<float>((void*)buffer.Data, (int)buffer.DataByteSize / sizeof(float)).Clear();
                }

                return 0;
            }

            Array.Clear(soundMixBuffer, 0, sampleCount);
            ReadOnlySpan<IPcmSource> soundSnapshot = soundSources.Snapshot;
            for (int i = 0; i < soundSnapshot.Length; i++)
            {
                soundSnapshot[i].MixInto(soundMixBuffer, frames);
            }

            soundLimiter.ProcessFloat32(soundMixBuffer.AsSpan(0, sampleCount), frames);
            isSilence = soundSnapshot.Length == 0;
            WriteSoundOutput(outputData, frames);
            return 0;
        }

        private void WriteSoundOutput(AudioBuffers outputData, int frameCount)
        {
            if (outputData.Count == 1)
            {
                AudioBuffer buffer = outputData[0];
                int outputSamples = Math.Min(frameCount * Channels, (int)buffer.DataByteSize / sizeof(float));
                Span<float> output = new((void*)buffer.Data, outputSamples);
                soundMixBuffer.AsSpan(0, outputSamples).CopyTo(output);
                return;
            }

            int bufferCount = Math.Min(outputData.Count, Channels);
            for (int channel = 0; channel < bufferCount; channel++)
            {
                AudioBuffer buffer = outputData[channel];
                int outputFrames = Math.Min(frameCount, (int)buffer.DataByteSize / sizeof(float));
                Span<float> output = new((void*)buffer.Data, outputFrames);
                for (int frame = 0; frame < outputFrames; frame++)
                {
                    output[frame] = soundMixBuffer[frame * Channels + channel];
                }
            }
        }

        private bool RenderMusicPcm(int frameCount)
        {
            int sampleCount = frameCount * Channels;
            if (musicPumpBuffer.Length < sampleCount)
            {
                musicPumpBuffer = new float[sampleCount];
            }

            Array.Clear(musicPumpBuffer, 0, sampleCount);
            bool hasActiveMusic = false;
            lock (musicSync)
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    IPcmSource source = sources[i];
                    hasActiveMusic |= source.IsActive;
                    source.MixInto(musicPumpBuffer, frameCount);
                }
            }

            if (!hasActiveMusic)
            {
                return false;
            }

            musicLimiter.ProcessFloat32(musicPumpBuffer.AsSpan(0, sampleCount), frameCount);
            return true;
        }

        private bool ScheduleMusicPcm(float[] pcm, int frameCount, uint generation)
        {
            lock (engineStateSync)
            {
                // Serialize scheduling with stop/reset. Rendering PCM deliberately happens
                // outside this lock: music sources can call DiscardBufferedAudio under musicSync.
                if (disposed || suspendedForBackground || !engine.Running || generation != musicGeneration)
                {
                    return false;
                }

                AVAudioPcmBuffer buffer = CreateMusicBuffer(pcm, frameCount);
                ScheduledMusicBlock block;
                bool fadeIn;
                lock (musicQueueSync)
                {
                    if (disposed || musicTransitionPending)
                    {
                        buffer.Dispose();
                        return false;
                    }

                    block = new ScheduledMusicBlock(this, buffer, frameCount, musicGeneration);
                    scheduledMusicBlocks.Add(block);
                    scheduledMusicFrames += frameCount;
                    fadeIn = musicFadeInPending;
                    musicFadeInPending = false;
                }

                if (fadeIn)
                {
                    musicMixer.OutputVolume = 0f;
                }

                try
                {
                    musicPlayer.ScheduleBuffer(buffer, null, 0, // Refill when the player renders the buffer; PlayedBack also waits
                                                                // for Bluetooth output latency and can starve the bounded queue.
                    AVAudioPlayerNodeCompletionCallbackType.Rendered, _ => OnMusicBufferCompleted(block));
                    if (!musicPlayer.Playing)
                    {
                        musicPlayer.Play();
                    }

                    if (fadeIn)
                    {
                        ScheduleMusicBusVolume(1f);
                    }

                    return true;
                }
                catch
                {
                    lock (musicQueueSync)
                    {
                        if (scheduledMusicBlocks.Remove(block))
                        {
                            scheduledMusicFrames = Math.Max(0, scheduledMusicFrames - frameCount);
                        }

                        musicFadeInPending |= fadeIn;
                    }

                    block.Dispose();
                    throw;
                }
            }
        }

        private AVAudioPcmBuffer CreateMusicBuffer(float[] pcm, int frameCount)
        {
            AVAudioPcmBuffer buffer = RentMusicBuffer();
            buffer.FrameLength = checked((uint)frameCount);
            nint channelData = buffer.FloatChannelData;
            if (channelData == 0)
            {
                buffer.Dispose();
                throw new InvalidOperationException("AVAudioPCMBuffer has no Float32 channel data.");
            }

            for (int channel = 0; channel < Channels; channel++)
            {
                nint channelPointer = Marshal.ReadIntPtr(channelData, channel * IntPtr.Size);
                if (channelPointer == 0)
                {
                    buffer.Dispose();
                    throw new InvalidOperationException("AVAudioPCMBuffer has an invalid channel pointer.");
                }

                Span<float> destination = new((void*)channelPointer, frameCount);
                for (int frame = 0; frame < frameCount; frame++)
                {
                    destination[frame] = pcm[frame * Channels + channel];
                }
            }

            return buffer;
        }

        private AVAudioPcmBuffer RentMusicBuffer()
        {
            lock (musicQueueSync)
            {
                if (musicBufferPool.TryPop(out AVAudioPcmBuffer? buffer))
                {
                    return buffer;
                }
            }

            return new AVAudioPcmBuffer(musicFormat, MusicPumpBlockFrames);
        }

        private static int GetSessionSampleRate()
        {
            double sessionSampleRate = AVAudioSession.SharedInstance().SampleRate;
            return sessionSampleRate > 0.0 ? Math.Max(1, (int)Math.Round(sessionSampleRate)) : DefaultSampleRate;
        }

        private void ReturnMusicBuffer(AVAudioPcmBuffer buffer)
        {
            bool releaseBuffer;
            lock (musicQueueSync)
            {
                releaseBuffer = disposed || musicBufferPool.Count >= musicBufferPoolCapacity;
                if (!releaseBuffer)
                {
                    buffer.FrameLength = 0;
                    musicBufferPool.Push(buffer);
                }
            }

            if (releaseBuffer)
            {
                buffer.Dispose();
            }
        }

        private int GetMusicPumpWaitTimeoutMilliseconds()
        {
            lock (musicQueueSync)
            {
                if (!musicTransitionPending)
                {
                    return Timeout.Infinite;
                }

                long remainingTicks = musicTransitionStopTimestamp - Stopwatch.GetTimestamp();
                if (remainingTicks <= 0)
                {
                    return 0;
                }

                return Math.Max(1, (int)Math.Ceiling(remainingTicks * 1000.0 / Stopwatch.Frequency));
            }
        }

        private void CompleteMusicTransitionIfReady()
        {
            lock (engineStateSync)
            {
                lock (musicQueueSync)
                {
                    if (!musicTransitionPending || Stopwatch.GetTimestamp() < musicTransitionStopTimestamp)
                    {
                        return;
                    }
                }

                StopScheduledMusic();
                musicMixer.OutputVolume = 0f;
                lock (musicQueueSync)
                {
                    musicFadeInPending = true;
                }
            }
        }

        private void StopScheduledMusic()
        {
            lock (engineStateSync)
            {
                ScheduledMusicBlock[] blocks;
                lock (musicQueueSync)
                {
                    musicGeneration++;
                    blocks = [.. scheduledMusicBlocks];
                    scheduledMusicBlocks.Clear();
                    scheduledMusicFrames = 0;
                    musicTransitionPending = false;
                    musicTransitionStopTimestamp = 0;
                }

                musicPlayer.Stop();
                foreach (ScheduledMusicBlock block in blocks)
                {
                    block.Dispose();
                }
            }
        }

        private void OnMusicBufferCompleted(ScheduledMusicBlock block)
        {
            lock (musicQueueSync)
            {
                if (block.Generation == musicGeneration && scheduledMusicBlocks.Remove(block))
                {
                    scheduledMusicFrames = Math.Max(0, scheduledMusicFrames - block.FrameCount);
                }
            }

            block.Dispose();
            RequestMusicPump();
        }

        private void ScheduleMusicBusVolume(float volume)
        {
            lock (engineStateSync)
            {
                if (musicMixerVolumeParameter == null)
                {
                    musicMixer.OutputVolume = volume;
                    return;
                }

                musicMixer.AUAudioUnit.ScheduleParameterBlock(AUEventSampleTime.Immediate, (uint)musicTransitionFrames, musicMixerVolumeParameter.Address, volume);
            }
        }

        private sealed class ScheduledMusicBlock : IDisposable
        {
            private readonly AppleAudioEngine owner;
            private AVAudioPcmBuffer? buffer;
            public ScheduledMusicBlock(AppleAudioEngine owner, AVAudioPcmBuffer buffer, int frameCount, uint generation)
            {
                this.owner = owner;
                this.buffer = buffer;
                FrameCount = frameCount;
                Generation = generation;
            }

            public int FrameCount { get; }
            public uint Generation { get; }

            public void Dispose()
            {
                AVAudioPcmBuffer? releasedBuffer = Interlocked.Exchange(ref buffer, null);
                if (releasedBuffer != null)
                {
                    owner.ReturnMusicBuffer(releasedBuffer);
                }
            }
        }
    }
}
