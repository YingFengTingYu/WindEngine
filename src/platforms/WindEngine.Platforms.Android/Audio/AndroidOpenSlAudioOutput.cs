using WindEngine.Platforms.Android;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace WindEngine.Platforms.Android.Audio
{
    /// <summary>
    /// Streams the engine's mixed PCM directly through Android's system OpenSL ES API.
    /// Used by compatibility mode and as the fallback when AAudio fails or disconnects.
    /// </summary>
    internal unsafe sealed partial class AndroidOpenSlAudioOutput : IDisposable
    {
        private const int BufferCount = 4;
        private const int BufferFrames = 512;
        private const int Channels = AndroidNativeAudioEngine.Channels;
        private readonly Action<short[], int> fillBuffer;
        private readonly Action<Exception> runtimeFailure;
        private readonly AutoResetEvent refillRequested = new(false);
        private readonly short[][] pcmBuffers = new short[BufferCount][];
        private readonly GCHandle[] pcmBufferHandles = new GCHandle[BufferCount];
        private GCHandle callbackHandle;
        private nint engineObject;
        private nint engineInterface;
        private nint outputMixObject;
        private nint playerObject;
        private nint playInterface;
        private nint bufferQueueInterface;
        private int nextBufferIndex;
        private int consumedBufferCount;
        private Thread refillThread;
        private volatile bool suspended;
        private int disposed;
        private int failureReported;
        public AndroidOpenSlAudioOutput(int sampleRate, Action<short[], int> fillBuffer, Action<Exception> runtimeFailure)
        {
            this.fillBuffer = fillBuffer ?? throw new ArgumentNullException(nameof(fillBuffer));
            this.runtimeFailure = runtimeFailure;
            try
            {
                callbackHandle = GCHandle.Alloc(this);
                for (int i = 0; i < BufferCount; i++)
                {
                    pcmBuffers[i] = new short[BufferFrames * Channels];
                    pcmBufferHandles[i] = GCHandle.Alloc(pcmBuffers[i], GCHandleType.Pinned);
                }

                InitializeOpenSl(sampleRate);
                refillThread = new Thread(RefillLoop)
                {
                    IsBackground = true,
                    Name = "WindEngine OpenSL audio feeder"
                };
                refillThread.Start();
                AndroidLog.Info("WindEngine", "Audio output started through direct C# OpenSL ES.");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Suspend()
        {
            if (Volatile.Read(ref disposed) != 0 || playInterface == 0)
            {
                return;
            }

            suspended = true;
            uint result = AndroidOpenSl.SetPlayState(playInterface, AndroidOpenSl.PlayStatePaused);
            if (result != AndroidOpenSl.Success)
            {
                // A failed pause can leave playback running; keep supplying its buffers.
                suspended = false;
                refillRequested.Set();
                ReportRuntimeFailure(new InvalidOperationException($"OpenSL ES pause failed: {result}."));
            }
        }

        public void Resume()
        {
            if (Volatile.Read(ref disposed) != 0 || playInterface == 0)
            {
                return;
            }

            suspended = false;
            refillRequested.Set();
            uint result = AndroidOpenSl.SetPlayState(playInterface, AndroidOpenSl.PlayStatePlaying);
            if (result != AndroidOpenSl.Success)
            {
                ReportRuntimeFailure(new InvalidOperationException($"OpenSL ES resume failed: {result}."));
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }

            refillRequested.Set();
            if (refillThread != null && refillThread.IsAlive && Environment.CurrentManagedThreadId != refillThread.ManagedThreadId)
            {
                refillThread.Join();
            }

            if (playInterface != 0)
            {
                _ = AndroidOpenSl.SetPlayState(playInterface, AndroidOpenSl.PlayStateStopped);
            }

            if (bufferQueueInterface != 0)
            {
                _ = AndroidOpenSl.ClearBufferQueue(bufferQueueInterface);
            }

            // Destroying the player waits for any in-flight buffer callback before
            // the callback GCHandle and pinned PCM buffers are released below.
            AndroidOpenSl.Destroy(playerObject);
            playerObject = 0;
            playInterface = 0;
            bufferQueueInterface = 0;
            AndroidOpenSl.Destroy(outputMixObject);
            outputMixObject = 0;
            AndroidOpenSl.Destroy(engineObject);
            engineObject = 0;
            engineInterface = 0;
            if (callbackHandle.IsAllocated)
            {
                callbackHandle.Free();
            }

            for (int i = 0; i < pcmBufferHandles.Length; i++)
            {
                if (pcmBufferHandles[i].IsAllocated)
                {
                    pcmBufferHandles[i].Free();
                }
            }

            refillRequested.Dispose();
        }

        private void InitializeOpenSl(int sampleRate)
        {
            nint createdEngineObject = 0;
            uint result = AndroidOpenSl.CreateEngine(&createdEngineObject);
            engineObject = createdEngineObject;
            CheckResult(result, "creating the engine");
            CheckResult(AndroidOpenSl.Realize(engineObject), "realizing the engine");
            nint acquiredEngineInterface = 0;
            result = AndroidOpenSl.GetEngineInterface(engineObject, &acquiredEngineInterface);
            engineInterface = acquiredEngineInterface;
            CheckResult(result, "getting the engine interface");
            nint createdOutputMixObject = 0;
            result = AndroidOpenSl.CreateOutputMix(engineInterface, &createdOutputMixObject);
            outputMixObject = createdOutputMixObject;
            CheckResult(result, "creating the output mix");
            CheckResult(AndroidOpenSl.Realize(outputMixObject), "realizing the output mix");
            SlDataLocatorAndroidSimpleBufferQueue bufferQueueLocator = new()
            {
                LocatorType = AndroidOpenSl.LocatorAndroidSimpleBufferQueue,
                BufferCount = BufferCount
            };
            SlDataFormatPcm pcmFormat = new()
            {
                FormatType = AndroidOpenSl.DataFormatPcm,
                ChannelCount = Channels,
                SamplesPerSecond = checked((uint)sampleRate * 1000),
                BitsPerSample = AndroidOpenSl.PcmSampleFormat16,
                ContainerSize = AndroidOpenSl.PcmSampleFormat16,
                ChannelMask = AndroidOpenSl.SpeakerFrontLeft | AndroidOpenSl.SpeakerFrontRight,
                Endianness = AndroidOpenSl.ByteOrderLittleEndian
            };
            SlDataLocatorOutputMix outputMixLocator = new()
            {
                LocatorType = AndroidOpenSl.LocatorOutputMix,
                OutputMix = outputMixObject
            };
            SlDataSource audioSource = new()
            {
                Locator = (nint)(&bufferQueueLocator),
                Format = (nint)(&pcmFormat)
            };
            SlDataSink audioSink = new()
            {
                Locator = (nint)(&outputMixLocator),
                Format = 0
            };
            nint createdPlayerObject = 0;
            result = AndroidOpenSl.CreateAudioPlayer(engineInterface, &createdPlayerObject, &audioSource, &audioSink);
            playerObject = createdPlayerObject;
            CheckResult(result, "creating the audio player");
            nint configurationInterface = 0;
            result = AndroidOpenSl.GetConfigurationInterface(playerObject, &configurationInterface);
            CheckResult(result, "getting the Android configuration interface");
            CheckResult(AndroidOpenSl.ConfigureMediaOutput(configurationInterface, OperatingSystem.IsAndroidVersionAtLeast(25)), "configuring media playback");
            CheckResult(AndroidOpenSl.Realize(playerObject), "realizing the audio player");
            nint acquiredPlayInterface = 0;
            result = AndroidOpenSl.GetPlayInterface(playerObject, &acquiredPlayInterface);
            playInterface = acquiredPlayInterface;
            CheckResult(result, "getting the play interface");
            nint acquiredBufferQueueInterface = 0;
            result = AndroidOpenSl.GetBufferQueueInterface(playerObject, &acquiredBufferQueueInterface);
            bufferQueueInterface = acquiredBufferQueueInterface;
            CheckResult(result, "getting the Android buffer queue interface");
            CheckResult(AndroidOpenSl.RegisterBufferQueueCallback(bufferQueueInterface, &OnBufferConsumed, (void*)GCHandle.ToIntPtr(callbackHandle)), "registering the buffer queue callback");
            for (int i = 0; i < BufferCount; i++)
            {
                fillBuffer(pcmBuffers[i], BufferFrames);
                CheckResult(EnqueueBuffer(i), "queueing an initial audio buffer");
            }

            nextBufferIndex = 0;
            CheckResult(AndroidOpenSl.SetPlayState(playInterface, AndroidOpenSl.PlayStatePlaying), "starting playback");
        }

        private uint EnqueueBuffer(int bufferIndex)
        {
            return AndroidOpenSl.Enqueue(bufferQueueInterface, (void*)pcmBufferHandles[bufferIndex].AddrOfPinnedObject(), checked((uint)(pcmBuffers[bufferIndex].Length * sizeof(short))));
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnBufferConsumed(nint bufferQueue, void* context)
        {
            if (context == null)
            {
                return;
            }

            try
            {
                AndroidOpenSlAudioOutput output = GCHandle.FromIntPtr((nint)context).Target as AndroidOpenSlAudioOutput;
                output?.HandleBufferConsumed();
            }
            catch (Exception ex)
            {
                // No exception may cross the unmanaged OpenSL ES callback boundary.
                AndroidLog.Error("WindEngine", $"OpenSL ES callback failed: {ex}");
            }
        }

        private void HandleBufferConsumed()
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return;
            }

            // OpenSL still owns the other queued arrays. Only return this slot and
            // wake the feeder; decoding and mixing must not run on the callback.
            Interlocked.Increment(ref consumedBufferCount);
            refillRequested.Set();
        }

        private void RefillLoop()
        {
            try
            {
                // This is a managed-created worker, so keep priority setup independent
                // of Java/JNI thread attachment in the NativeAOT runtime.
                // Linux PRIO_PROCESS with who=0 applies to the calling thread.
                const int PrioProcess = 0;
                const int AudioPriority = -16;
                if (SetPriority(PrioProcess, 0, AudioPriority) != 0)
                {
                    AndroidLog.Info("WindEngine", $"Unable to raise OpenSL feeder priority: errno {Marshal.GetLastPInvokeError()}.");
                }
            }
            catch (Exception ex)
            {
                AndroidLog.Info("WindEngine", $"Unable to raise OpenSL feeder priority: {ex.Message}");
            }

            while (Volatile.Read(ref disposed) == 0)
            {
                refillRequested.WaitOne();
                while (Volatile.Read(ref disposed) == 0 && !suspended && Volatile.Read(ref consumedBufferCount) > 0)
                {
                    Interlocked.Decrement(ref consumedBufferCount);
                    int bufferIndex = nextBufferIndex;
                    nextBufferIndex = (nextBufferIndex + 1) % BufferCount;
                    try
                    {
                        fillBuffer(pcmBuffers[bufferIndex], BufferFrames);
                    }
                    catch (Exception ex)
                    {
                        Array.Clear(pcmBuffers[bufferIndex]);
                        ReportRuntimeFailure(ex);
                    }

                    if (Volatile.Read(ref disposed) != 0)
                    {
                        return;
                    }

                    uint result = EnqueueBuffer(bufferIndex);
                    if (result != AndroidOpenSl.Success)
                    {
                        ReportRuntimeFailure(new InvalidOperationException($"OpenSL ES buffer enqueue failed: {result}."));
                        return;
                    }
                }
            }
        }

        [LibraryImport("libc.so", EntryPoint = "setpriority", SetLastError = true)]
        private static partial int SetPriority(int which, uint who, int priority);
        private void ReportRuntimeFailure(Exception exception)
        {
            if (Interlocked.Exchange(ref failureReported, 1) != 0)
            {
                return;
            }

            try
            {
                runtimeFailure?.Invoke(exception);
            }
            catch (Exception ex)
            {
                AndroidLog.Error("WindEngine", $"OpenSL ES failure reporter failed: {ex}");
            }
        }

        private static void CheckResult(uint result, string operation)
        {
            if (result != AndroidOpenSl.Success)
            {
                throw new InvalidOperationException($"OpenSL ES error {result} while {operation}.");
            }
        }
    }
}
