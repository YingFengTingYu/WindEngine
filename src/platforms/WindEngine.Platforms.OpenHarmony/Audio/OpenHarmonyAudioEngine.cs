using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony
{
    internal unsafe sealed class OpenHarmonyAudioEngine : IAudioDevice, IDisposable
    {
        public const int SampleRate = 44100;
        public const int Channels = 2;
        private const int FrameSizeInCallback = 512;
        private readonly object rendererSync = new();
        private readonly PcmSourceSet sounds = new();
        private readonly BufferedPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private readonly GCHandle userDataHandle;
        private readonly float[] mixBuffer = new float[FrameSizeInCallback * Channels];
        private OH_AudioRenderer* renderer;
        private volatile bool disposed;
        internal OpenHarmonyAudioEngine()
        {
            userDataHandle = GCHandle.Alloc(this);
            try
            {
                renderer = CreateRenderer((void*)GCHandle.ToIntPtr(userDataHandle));
                AudioFormat mixFormat = new(SampleRate, Channels);
                bool supportsThreads = true;
                int musicTargetFrames = Math.Max(FrameSizeInCallback * 4, SampleRate / 8);
                musicBus = new BufferedPcmBus(mixFormat, FrameSizeInCallback, musicTargetFrames, musicTargetFrames * 2 + FrameSizeInCallback, supportsThreads);
                limiter = new AudioOutputLimiter(SampleRate);
                Check(OHAudio.OH_AudioRenderer_Start(renderer), nameof(OHAudio.OH_AudioRenderer_Start));
            }
            catch
            {
                disposed = true;
                musicBus?.Dispose();
                if (renderer != null)
                {
                    _ = OHAudio.OH_AudioRenderer_Release(renderer);
                    renderer = null;
                }

                userDataHandle.Free();
                throw;
            }
        }

        public AudioFormat MixFormat => new(SampleRate, Channels);

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.RegisterSource(source);
            }
            else
            {
                sounds.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.UnregisterSource(source);
            }
            else
            {
                sounds.Remove(source);
            }
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.WithLock(action);
            }
            else
            {
                sounds.WithLock(action);
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action)
        {
            return bus == AudioBus.Music ? musicBus.TryWithLock(action) : sounds.TryWithLock(action);
        }

        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.Discard();
            }
        }

        public void PumpAudio()
        {
            musicBus.Pump();
        }

        public void FlushAudio()
        {
        }

        public void Dispose()
        {
            lock (rendererSync)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                if (renderer != null)
                {
                    _ = OHAudio.OH_AudioRenderer_Stop(renderer);
                    _ = OHAudio.OH_AudioRenderer_Release(renderer);
                    renderer = null;
                }
            }

            musicBus.Dispose();
            if (userDataHandle.IsAllocated)
            {
                userDataHandle.Free();
            }
        }

        internal void SuspendRenderer()
        {
            lock (rendererSync)
            {
                if (disposed || renderer == null || !TryGetRendererState(out OH_AudioStream_State state) || state != OH_AudioStream_State.AUDIOSTREAM_STATE_RUNNING)
                {
                    return;
                }

                OH_AudioStream_Result result = OHAudio.OH_AudioRenderer_Pause(renderer);
                if (result != OH_AudioStream_Result.AUDIOSTREAM_SUCCESS)
                {
                    Hilog.Error("WindEngine", $"OH_AudioRenderer_Pause failed: {result}");
                }
            }
        }

        internal void ResumeRenderer()
        {
            lock (rendererSync)
            {
                if (disposed || renderer == null)
                {
                    return;
                }

                if (TryGetRendererState(out OH_AudioStream_State state) && state == OH_AudioStream_State.AUDIOSTREAM_STATE_RUNNING)
                {
                    return;
                }

                OH_AudioStream_Result result = OHAudio.OH_AudioRenderer_Start(renderer);
                if (result != OH_AudioStream_Result.AUDIOSTREAM_SUCCESS)
                {
                    Hilog.Error("WindEngine", $"OH_AudioRenderer_Start after foreground failed: {result}");
                }
            }
        }

        private bool TryGetRendererState(out OH_AudioStream_State state)
        {
            OH_AudioStream_State currentState = OH_AudioStream_State.AUDIOSTREAM_STATE_NEW;
            OH_AudioStream_Result result = OHAudio.OH_AudioRenderer_GetCurrentState(renderer, &currentState);
            state = currentState;
            if (result == OH_AudioStream_Result.AUDIOSTREAM_SUCCESS)
            {
                return true;
            }

            Hilog.Error("WindEngine", $"OH_AudioRenderer_GetCurrentState failed: {result}");
            return false;
        }

        private static OH_AudioRenderer* CreateRenderer(void* userData)
        {
            OH_AudioStreamBuilder* builder = null;
            OH_AudioRenderer* audioRenderer = null;
            Check(OHAudio.OH_AudioStreamBuilder_Create(&builder, OH_AudioStream_Type.AUDIOSTREAM_TYPE_RENDERER), nameof(OHAudio.OH_AudioStreamBuilder_Create));
            try
            {
                Check(OHAudio.OH_AudioStreamBuilder_SetSamplingRate(builder, SampleRate), nameof(OHAudio.OH_AudioStreamBuilder_SetSamplingRate));
                Check(OHAudio.OH_AudioStreamBuilder_SetChannelCount(builder, Channels), nameof(OHAudio.OH_AudioStreamBuilder_SetChannelCount));
                Check(OHAudio.OH_AudioStreamBuilder_SetSampleFormat(builder, OH_AudioStream_SampleFormat.AUDIOSTREAM_SAMPLE_S16LE), nameof(OHAudio.OH_AudioStreamBuilder_SetSampleFormat));
                Check(OHAudio.OH_AudioStreamBuilder_SetEncodingType(builder, OH_AudioStream_EncodingType.AUDIOSTREAM_ENCODING_TYPE_RAW), nameof(OHAudio.OH_AudioStreamBuilder_SetEncodingType));
                OH_AudioStream_Result latencyResult = OHAudio.OH_AudioStreamBuilder_SetLatencyMode(builder, OH_AudioStream_LatencyMode.AUDIOSTREAM_LATENCY_MODE_FAST);
                if (latencyResult != OH_AudioStream_Result.AUDIOSTREAM_SUCCESS)
                {
                    Check(OHAudio.OH_AudioStreamBuilder_SetLatencyMode(builder, OH_AudioStream_LatencyMode.AUDIOSTREAM_LATENCY_MODE_NORMAL), nameof(OHAudio.OH_AudioStreamBuilder_SetLatencyMode));
                }

                Check(OHAudio.OH_AudioStreamBuilder_SetRendererInfo(builder, OH_AudioStream_Usage.AUDIOSTREAM_USAGE_GAME), nameof(OHAudio.OH_AudioStreamBuilder_SetRendererInfo));
                Check(OHAudio.OH_AudioStreamBuilder_SetFrameSizeInCallback(builder, FrameSizeInCallback), nameof(OHAudio.OH_AudioStreamBuilder_SetFrameSizeInCallback));
                Check(OHAudio.OH_AudioStreamBuilder_SetRendererWriteDataCallback(builder, &OnWriteData, userData), nameof(OHAudio.OH_AudioStreamBuilder_SetRendererWriteDataCallback));
                Check(OHAudio.OH_AudioStreamBuilder_GenerateRenderer(builder, &audioRenderer), nameof(OHAudio.OH_AudioStreamBuilder_GenerateRenderer));
                return audioRenderer;
            }
            catch
            {
                if (audioRenderer != null)
                {
                    _ = OHAudio.OH_AudioRenderer_Release(audioRenderer);
                }

                throw;
            }
            finally
            {
                if (builder != null)
                {
                    _ = OHAudio.OH_AudioStreamBuilder_Destroy(builder);
                }
            }
        }

        private static void Check(OH_AudioStream_Result result, string operation)
        {
            if (result != OH_AudioStream_Result.AUDIOSTREAM_SUCCESS)
            {
                throw new InvalidOperationException($"{operation} failed: {result}");
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static OH_AudioData_Callback_Result OnWriteData(OH_AudioRenderer* renderer, void* userData, void* audioData, int audioDataSize)
        {
            if (audioData == null || audioDataSize <= 0)
            {
                return OH_AudioData_Callback_Result.AUDIO_DATA_CALLBACK_RESULT_VALID;
            }

            Span<byte> audioBytes = new(audioData, audioDataSize);
            audioBytes.Clear();
            try
            {
                if (userData == null || GCHandle.FromIntPtr((nint)userData).Target is not OpenHarmonyAudioEngine engine || engine.disposed)
                {
                    return OH_AudioData_Callback_Result.AUDIO_DATA_CALLBACK_RESULT_VALID;
                }

                engine.FillAudio((short*)audioData, audioDataSize / (Channels * sizeof(short)));
                return OH_AudioData_Callback_Result.AUDIO_DATA_CALLBACK_RESULT_VALID;
            }
            catch (Exception ex)
            {
                audioBytes.Clear();
                Hilog.Error("WindEngine", $"OpenHarmony audio callback failed: {ex.Message}");
                return OH_AudioData_Callback_Result.AUDIO_DATA_CALLBACK_RESULT_INVALID;
            }
        }

        private void FillAudio(short* audioData, int totalFrameCount)
        {
            Span<short> output = new(audioData, totalFrameCount * Channels);
            int outputFrameOffset = 0;
            while (outputFrameOffset < totalFrameCount)
            {
                int frameCount = Math.Min(FrameSizeInCallback, totalFrameCount - outputFrameOffset);
                int sampleCount = frameCount * Channels;
                Array.Clear(mixBuffer, 0, sampleCount);
                musicBus.MixInto(mixBuffer, frameCount);
                ReadOnlySpan<IPcmSource> soundSnapshot = sounds.Snapshot;
                for (int i = 0; i < soundSnapshot.Length; i++)
                {
                    soundSnapshot[i].MixInto(mixBuffer, frameCount);
                }

                limiter.ConvertToPcm16(mixBuffer.AsSpan(0, sampleCount), output.Slice(outputFrameOffset * Channels, sampleCount), frameCount);
                outputFrameOffset += frameCount;
            }
        }
    }
}
