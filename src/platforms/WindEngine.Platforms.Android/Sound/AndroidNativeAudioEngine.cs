using global::Android.Content;
using global::Android.Media;
using WindEngine.Platforms.Android;
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace WindEngine.Platforms.Android
{
    internal unsafe sealed class AndroidNativeAudioEngine : IAudioDevice, IDisposable
    {
        public const int DefaultSampleRate = 48000;
        public const int Channels = 2;
        private const int AudioBlockFrames = 512;
        private const int StateCheckIntervalMilliseconds = 100;
        private static readonly TimeSpan StartStateTimeout = TimeSpan.FromSeconds(2);
        private readonly PcmSourceSet sounds = new();
        private readonly AndroidMusicPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private readonly float[] mixBuffer = new float[AudioBlockFrames * Channels];
        private readonly object outputLock = new();
        private readonly AutoResetEvent outputControlSignal = new(false);
        private AAudioStream* stream;
        private AndroidOpenSlAudioOutput openSlOutput;
        private Thread outputControlThread;
        private GCHandle callbackHandle;
        private int outputSampleRate = DefaultSampleRate;
        private int fallbackRequested;
        private int fallbackError;
        private int aaudioXRunCount;
        private volatile bool disposed;
        private volatile bool suspended;
        public AndroidNativeAudioEngine(Context context, bool lowLatency)
        {
            try
            {
                ConfigureApplicationCapturePolicy(context);
                // AAudio low-latency mode is opt-in on Android 11+; OpenSL ES remains
                // the default for compatibility with older devices and screen recording.
                bool useOpenSlEs = !lowLatency || !OperatingSystem.IsAndroidVersionAtLeast(30);
                if (!useOpenSlEs)
                {
                    callbackHandle = GCHandle.Alloc(this);
                    stream = CreateRenderer((void*)GCHandle.ToIntPtr(callbackHandle));
                    outputSampleRate = GetStreamSampleRate(stream);
                }

                AudioFormat mixFormat = new(outputSampleRate, Channels);
                bool supportsThreads = true;
                int musicTargetFrames = Math.Max(AudioBlockFrames * 4, outputSampleRate / 8);
                musicBus = new AndroidMusicPcmBus(mixFormat, AudioBlockFrames, musicTargetFrames, musicTargetFrames * 2 + AudioBlockFrames, supportsThreads, useOpenSlEs);
                limiter = new AudioOutputLimiter(outputSampleRate);
                if (useOpenSlEs)
                {
                    AndroidLog.Info("WindEngine", "Using OpenSL ES audio output for Android compatibility.");
                    openSlOutput = new AndroidOpenSlAudioOutput(outputSampleRate, FillAudio, OnOpenSlRuntimeFailure);
                }
                else
                {
                    int startResult = AAudio.AAudioStream_requestStart(stream);
                    if (startResult == (int)AAudioResult.Ok)
                    {
                        outputControlThread = new Thread(MonitorAAudioState)
                        {
                            IsBackground = true,
                            Name = "WindEngine AAudio Monitor"
                        };
                        outputControlThread.Start();
                    }
                    else if (!SwitchToOpenSlFallback($"AAudio start request failed: {startResult}"))
                    {
                        throw new InvalidOperationException($"AAudio and OpenSL ES both failed to start (AAudio result: {startResult}).");
                    }
                }
            }
            catch
            {
                disposed = true;
                openSlOutput?.Dispose();
                openSlOutput = null;
                musicBus?.Dispose();
                if (stream != null)
                {
                    _ = AAudio.AAudioStream_close(stream);
                    stream = null;
                }

                if (callbackHandle.IsAllocated)
                {
                    callbackHandle.Free();
                }

                outputControlSignal.Dispose();
                throw;
            }
        }

        public AudioFormat MixFormat => new(outputSampleRate, Channels);

        public void SuspendForBackground() => SuspendStream();
        public void ResumeFromBackground() => ResumeStream();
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
            if (disposed)
            {
                return;
            }

            disposed = true;
            outputControlSignal.Set();
            if (outputControlThread != null && Thread.CurrentThread != outputControlThread)
            {
                outputControlThread.Join();
            }

            AAudioStream* aaudioStream;
            AndroidOpenSlAudioOutput fallbackOutput;
            lock (outputLock)
            {
                aaudioStream = stream;
                stream = null;
                fallbackOutput = openSlOutput;
                openSlOutput = null;
            }

            CloseAAudioStream(aaudioStream);
            fallbackOutput?.Dispose();
            musicBus.Dispose();
            if (callbackHandle.IsAllocated)
            {
                callbackHandle.Free();
            }

            outputControlSignal.Dispose();
        }

        private void SuspendStream()
        {
            if (disposed)
            {
                return;
            }

            AndroidOpenSlAudioOutput fallbackOutput;
            lock (outputLock)
            {
                suspended = true;
                fallbackOutput = openSlOutput;
                if (stream != null)
                {
                    int result = AAudio.AAudioStream_requestPause(stream);
                    if (result != (int)AAudioResult.Ok)
                    {
                        AndroidLog.Error("WindEngine", $"AAudioStream_requestPause failed: {result}");
                    }
                }
            }

            fallbackOutput?.Suspend();
            outputControlSignal.Set();
        }

        private void ResumeStream()
        {
            if (disposed)
            {
                return;
            }

            AndroidOpenSlAudioOutput fallbackOutput;
            lock (outputLock)
            {
                suspended = false;
                fallbackOutput = openSlOutput;
                if (stream != null)
                {
                    int result = AAudio.AAudioStream_requestStart(stream);
                    if (result != (int)AAudioResult.Ok)
                    {
                        AndroidLog.Error("WindEngine", $"AAudioStream_requestStart after foreground failed: {result}");
                        RequestOpenSlFallback(result);
                    }
                }
            }

            fallbackOutput?.Resume();
            outputControlSignal.Set();
        }

        private static AAudioStream* CreateRenderer(void* userData)
        {
            AAudioStreamBuilder* builder = null;
            AAudioStream* audioStream = null;
            Check(AAudio.AAudio_createStreamBuilder(&builder), nameof(AAudio.AAudio_createStreamBuilder));
            try
            {
                AAudio.AAudioStreamBuilder_setDirection(builder, AAudioDirection.Output);
                AAudio.AAudioStreamBuilder_setSharingMode(builder, AAudioSharingMode.Exclusive);
                AAudio.AAudioStreamBuilder_setPerformanceMode(builder, AAudioPerformanceMode.LowLatency);
                if (OperatingSystem.IsAndroidVersionAtLeast(28))
                {
                    AAudio.AAudioStreamBuilder_setUsage(builder, AAudioUsage.Game);
                    AAudio.AAudioStreamBuilder_setContentType(builder, AAudioContentType.Music);
                }

                if (OperatingSystem.IsAndroidVersionAtLeast(29))
                {
                    AAudio.AAudioStreamBuilder_setAllowedCapturePolicy(builder, AAudioAllowedCapturePolicy.All);
                }

                AAudio.AAudioStreamBuilder_setChannelCount(builder, Channels);
                AAudio.AAudioStreamBuilder_setFormat(builder, AAudioFormat.PcmI16);
                AAudio.AAudioStreamBuilder_setDataCallback(builder, &OnAudioReady, userData);
                AAudio.AAudioStreamBuilder_setErrorCallback(builder, &OnAudioError, userData);
                int openResult = AAudio.AAudioStreamBuilder_openStream(builder, &audioStream);
                if (openResult != (int)AAudioResult.Ok)
                {
                    if (audioStream != null)
                    {
                        _ = AAudio.AAudioStream_close(audioStream);
                        audioStream = null;
                    }

                    AndroidLog.Info("WindEngine", $"AAudio exclusive stream unavailable ({openResult}); retrying shared mode.");
                    AAudio.AAudioStreamBuilder_setSharingMode(builder, AAudioSharingMode.Shared);
                    Check(AAudio.AAudioStreamBuilder_openStream(builder, &audioStream), nameof(AAudio.AAudioStreamBuilder_openStream));
                }

                ConfigureLowLatencyBuffer(audioStream);
                LogStreamConfiguration(audioStream);
                return audioStream;
            }
            catch
            {
                if (audioStream != null)
                {
                    _ = AAudio.AAudioStream_close(audioStream);
                }

                throw;
            }
            finally
            {
                if (builder != null)
                {
                    _ = AAudio.AAudioStreamBuilder_delete(builder);
                }
            }
        }

        private static void ConfigureApplicationCapturePolicy(Context context)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                return;
            }

            if (context?.GetSystemService(Context.AudioService) is not AudioManager audioManager)
            {
                AndroidLog.Error("WindEngine", "Unable to obtain AudioManager for playback capture policy.");
                return;
            }

            audioManager.AllowedCapturePolicy = CapturePolicies.ByAll;
            AndroidLog.Info("WindEngine", $"Android application audio capture policy: {audioManager.AllowedCapturePolicy}.");
        }

        private static void LogStreamConfiguration(AAudioStream* audioStream)
        {
            AAudioSharingMode sharingMode = AAudio.AAudioStream_getSharingMode(audioStream);
            AAudioPerformanceMode performanceMode = AAudio.AAudioStream_getPerformanceMode(audioStream);
            string usage = OperatingSystem.IsAndroidVersionAtLeast(28) ? AAudio.AAudioStream_getUsage(audioStream).ToString() : "Unavailable";
            string contentType = OperatingSystem.IsAndroidVersionAtLeast(28) ? AAudio.AAudioStream_getContentType(audioStream).ToString() : "Unavailable";
            string capturePolicy = OperatingSystem.IsAndroidVersionAtLeast(29) ? AAudio.AAudioStream_getAllowedCapturePolicy(audioStream).ToString() : "Unavailable";
            AndroidLog.Info("WindEngine", $"AAudio output: sharing={sharingMode}, performance={performanceMode}, " + $"usage={usage}, content={contentType}, capture={capturePolicy}.");
        }

        private static int GetStreamSampleRate(AAudioStream* audioStream)
        {
            int sampleRate = AAudio.AAudioStream_getSampleRate(audioStream);
            return sampleRate > 0 ? sampleRate : DefaultSampleRate;
        }

        private static void Check(int result, string operation)
        {
            if (result != (int)AAudioResult.Ok)
            {
                throw new InvalidOperationException($"{operation} failed: {result}");
            }
        }

        private static void ConfigureLowLatencyBuffer(AAudioStream* audioStream)
        {
            int framesPerBurst = AAudio.AAudioStream_getFramesPerBurst(audioStream);
            if (framesPerBurst <= 0)
            {
                AndroidLog.Error("WindEngine", "AAudio did not report a valid frames-per-burst value.");
                return;
            }

            int bufferFrames = framesPerBurst * 2;
            int capacityFrames = AAudio.AAudioStream_getBufferCapacityInFrames(audioStream);
            if (capacityFrames > 0)
            {
                bufferFrames = Math.Min(bufferFrames, capacityFrames);
            }

            int actualBufferFrames = AAudio.AAudioStream_setBufferSizeInFrames(audioStream, bufferFrames);
            if (actualBufferFrames <= 0)
            {
                AndroidLog.Error("WindEngine", $"AAudio failed to set a double-burst buffer ({bufferFrames} frames): {actualBufferFrames}.");
            }
            else
            {
                AndroidLog.Info("WindEngine", $"AAudio buffer tuned to {actualBufferFrames} frames ({framesPerBurst} per burst).");
            }
        }

        private void MonitorAAudioState()
        {
            long nonStartedSince = Stopwatch.GetTimestamp();
            AAudioStreamState previousState = AAudioStreamState.Unknown;
            while (!disposed)
            {
                if (Interlocked.Exchange(ref fallbackRequested, 0) != 0)
                {
                    int error = Volatile.Read(ref fallbackError);
                    string reason = error == (int)AAudioResult.Disconnected ? "AAudio reported DISCONNECTED" : $"AAudio error callback reported {error}";
                    SwitchToOpenSlFallback(reason);
                    return;
                }

                AAudioStreamState state;
                lock (outputLock)
                {
                    if (stream == null)
                    {
                        return;
                    }

                    state = AAudio.AAudioStream_getState(stream);
                }

                if (state != previousState)
                {
                    AndroidLog.Info("WindEngine", $"AAudio stream state: {state}.");
                    previousState = state;
                }

                if (state == AAudioStreamState.Disconnected)
                {
                    SwitchToOpenSlFallback("AAudio state became DISCONNECTED");
                    return;
                }

                if (state == AAudioStreamState.Started || suspended)
                {
                    nonStartedSince = Stopwatch.GetTimestamp();
                    if (!suspended)
                    {
                        TuneAAudioBufferAfterUnderrun();
                    }
                }
                else if (Stopwatch.GetElapsedTime(nonStartedSince) >= StartStateTimeout)
                {
                    SwitchToOpenSlFallback($"AAudio did not enter Started within {StartStateTimeout.TotalSeconds:0.#} seconds " + $"(state={state})");
                    return;
                }

                outputControlSignal.WaitOne(StateCheckIntervalMilliseconds);
            }
        }

        private void TuneAAudioBufferAfterUnderrun()
        {
            lock (outputLock)
            {
                AAudioStream* currentStream = stream;
                if (currentStream == null)
                {
                    return;
                }

                int xrunCount = AAudio.AAudioStream_getXRunCount(currentStream);
                if (xrunCount <= 0)
                {
                    return;
                }

                int previousXRunCount = Volatile.Read(ref aaudioXRunCount);
                if (xrunCount <= previousXRunCount)
                {
                    return;
                }

                Volatile.Write(ref aaudioXRunCount, xrunCount);
                int framesPerBurst = AAudio.AAudioStream_getFramesPerBurst(currentStream);
                int currentBufferFrames = AAudio.AAudioStream_getBufferSizeInFrames(currentStream);
                int capacityFrames = AAudio.AAudioStream_getBufferCapacityInFrames(currentStream);
                if (framesPerBurst <= 0 || currentBufferFrames <= 0 || capacityFrames <= currentBufferFrames)
                {
                    return;
                }

                int requestedBufferFrames = Math.Min(capacityFrames, currentBufferFrames + framesPerBurst);
                int actualBufferFrames = AAudio.AAudioStream_setBufferSizeInFrames(currentStream, requestedBufferFrames);
                AndroidLog.Info("WindEngine", $"AAudio xrun count increased to {xrunCount}; buffer {currentBufferFrames} -> " + $"{actualBufferFrames} frames.");
            }
        }

        private void RequestOpenSlFallback(int error)
        {
            if (disposed)
            {
                return;
            }

            Volatile.Write(ref fallbackError, error);
            Interlocked.Exchange(ref fallbackRequested, 1);
            outputControlSignal.Set();
        }

        private bool SwitchToOpenSlFallback(string reason)
        {
            if (disposed)
            {
                return false;
            }

            AndroidLog.Error("WindEngine", $"{reason}; switching audio output to OpenSL ES.");
            AAudioStream* failedStream;
            lock (outputLock)
            {
                if (disposed || openSlOutput != null)
                {
                    return openSlOutput != null;
                }

                failedStream = stream;
                stream = null;
            }

            CloseAAudioStream(failedStream);
            AndroidOpenSlAudioOutput fallbackOutput;
            try
            {
                musicBus.UseOpenSlOutput();
                fallbackOutput = new AndroidOpenSlAudioOutput(outputSampleRate, FillAudio, OnOpenSlRuntimeFailure);
            }
            catch (Exception ex)
            {
                AndroidLog.Error("WindEngine", $"OpenSL ES fallback failed: {ex}");
                return false;
            }

            bool disposeFallback;
            bool suspendFallback;
            lock (outputLock)
            {
                disposeFallback = disposed;
                suspendFallback = suspended;
                if (!disposeFallback)
                {
                    openSlOutput = fallbackOutput;
                }
            }

            if (disposeFallback)
            {
                fallbackOutput.Dispose();
                return false;
            }

            if (suspendFallback)
            {
                fallbackOutput.Suspend();
            }

            return true;
        }

        private static void CloseAAudioStream(AAudioStream* audioStream)
        {
            if (audioStream == null)
            {
                return;
            }

            _ = AAudio.AAudioStream_requestStop(audioStream);
            _ = AAudio.AAudioStream_close(audioStream);
        }

        private static void OnOpenSlRuntimeFailure(Exception exception)
        {
            AndroidLog.Error("WindEngine", $"OpenSL ES output stopped unexpectedly: {exception}");
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static AAudioDataCallbackResult OnAudioReady(AAudioStream* stream, void* userData, void* audioData, int numFrames)
        {
            if (userData == null || audioData == null || numFrames <= 0)
            {
                return AAudioDataCallbackResult.Continue;
            }

            AndroidNativeAudioEngine engine = (AndroidNativeAudioEngine)GCHandle.FromIntPtr((nint)userData).Target;
            if (engine == null || engine.disposed)
            {
                ClearAudioData(audioData, numFrames);
                return AAudioDataCallbackResult.Continue;
            }

            try
            {
                engine.FillAudio((short*)audioData, numFrames);
            }
            catch (Exception ex)
            {
                ClearAudioData(audioData, numFrames);
                AndroidLog.Error("WindEngine", $"Android native audio callback failed: {ex.Message}");
            }

            return AAudioDataCallbackResult.Continue;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnAudioError(AAudioStream* stream, void* userData, int error)
        {
            if (userData == null)
            {
                return;
            }

            AndroidNativeAudioEngine engine = (AndroidNativeAudioEngine)GCHandle.FromIntPtr((nint)userData).Target;
            engine?.RequestOpenSlFallback(error);
        }

        private static void ClearAudioData(void* audioData, int frameCount)
        {
            Span<short> output = new(audioData, frameCount * Channels);
            output.Clear();
        }

        private void FillAudio(short* audioData, int totalFrameCount)
        {
            Span<short> output = new(audioData, totalFrameCount * Channels);
            FillAudio(output, totalFrameCount);
        }

        private void FillAudio(short[] audioData, int totalFrameCount)
        {
            FillAudio(audioData.AsSpan(0, totalFrameCount * Channels), totalFrameCount);
        }

        private void FillAudio(Span<short> output, int totalFrameCount)
        {
            int outputFrameOffset = 0;
            while (outputFrameOffset < totalFrameCount)
            {
                int frameCount = Math.Min(AudioBlockFrames, totalFrameCount - outputFrameOffset);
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
