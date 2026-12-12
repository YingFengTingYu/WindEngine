namespace WindEngine.Platforms.Windows.Audio
{
    using WindEngine;
    using System;
    using System.Runtime.InteropServices;
    using System.Threading;

    internal unsafe sealed class WasapiAudioOutput : IDisposable
    {
        private const uint ClsContextAll = 23;
        private const int RenderDataFlow = 0;
        private const int MultimediaRole = 1;
        private const int SharedMode = 0;
        private const uint StreamFlagsEventCallback = 0x00040000;
        private const uint StreamFlagsSrcDefaultQuality = 0x08000000;
        private const uint StreamFlagsAutoConvertPcm = 0x80000000;
        private const uint BufferFlagsSilent = 0x00000002;
        private const uint WaitObject0 = 0;
        private const uint WaitTimeout = 258;
        private const uint DefaultDevicePollIntervalMilliseconds = 500;
        private const int ReconnectDelayMilliseconds = 500;
        private const long DefaultRequestedBufferDuration = 300_000;
        private const long LowLatencyRequestedBufferDuration = 100_000;
        private static readonly Guid deviceEnumeratorClassId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid deviceEnumeratorInterfaceId = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
        private static readonly Guid audioClientInterfaceId = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
        private static readonly Guid audioRenderClientInterfaceId = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
        private readonly Action<IntPtr, int> fillAudio;
        private readonly bool lowLatency;
        private readonly ManualResetEventSlim initializationCompleted = new(false);
        private readonly ManualResetEventSlim startRequested = new(false);
        private readonly ManualResetEventSlim shutdownRequested = new(false);
        private readonly Thread renderThread;
        private bool initializationSucceeded;
        private volatile bool disposed;
        internal static string LastInitializationError { get; private set; } = string.Empty;

        private WasapiAudioOutput(Action<IntPtr, int> fillAudio, bool lowLatency)
        {
            this.fillAudio = fillAudio;
            this.lowLatency = lowLatency;
            this.renderThread = new Thread(RenderThreadProc)
            {
                IsBackground = true,
                Name = "WindEngine WASAPI output"
            };
            this.renderThread.Start();
        }

        public int SampleRate { get; private set; }
        internal int LastPaddingFrames => Volatile.Read(ref lastPadding);
        internal int BufferFrames => Volatile.Read(ref bufferFrames);
        private int lastPadding, bufferFrames;

        public static bool TryCreate(Action<IntPtr, int> fillAudio, bool lowLatency, out WasapiAudioOutput output)
        {
            LastInitializationError = string.Empty;
            output = new WasapiAudioOutput(fillAudio, lowLatency);
            if (output.initializationCompleted.Wait(5000) && output.initializationSucceeded)
            {
                return true;
            }

            output.Dispose();
            output = null;
            return false;
        }

        public void Start()
        {
            if (!this.disposed)
            {
                this.startRequested.Set();
            }
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.startRequested.Set();
            this.shutdownRequested.Set();
            if (this.renderThread.IsAlive && Environment.CurrentManagedThreadId != this.renderThread.ManagedThreadId)
            {
                _ = this.renderThread.Join(2000);
            }

            if (!this.renderThread.IsAlive)
            {
                this.initializationCompleted.Dispose();
                this.startRequested.Dispose();
                this.shutdownRequested.Dispose();
            }
        }

        private void RenderThreadProc()
        {
            IntPtr mmcssHandle = IntPtr.Zero;
            int coInitializeResult = Native.CoInitializeEx(IntPtr.Zero, 0);
            string lastReconnectError = string.Empty;
            try
            {
                while (!this.disposed)
                {
                    void* enumerator = null;
                    void* device = null;
                    void* audioClient = null;
                    void* renderClient = null;
                    IntPtr audioEvent = IntPtr.Zero;
                    bool audioClientStarted = false;
                    bool reconnectImmediately = false;
                    try
                    {
                        CreateDeviceEnumerator(&enumerator);
                        InitializeAudioClient(enumerator, &device, &audioClient, &renderClient, out audioEvent, out uint bufferFrameCount, out string deviceId);
                        lastReconnectError = string.Empty;
                        LastInitializationError = string.Empty;
                        if (!this.initializationSucceeded)
                        {
                            this.initializationSucceeded = true;
                            this.initializationCompleted.Set();
                        }

                        this.startRequested.Wait();
                        if (this.disposed)
                        {
                            return;
                        }

                        if (mmcssHandle == IntPtr.Zero)
                        {
                            uint taskIndex = 0;
                            try
                            {
                                mmcssHandle = Native.AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);
                            }
                            catch (DllNotFoundException)
                            {
                            }
                            catch (EntryPointNotFoundException)
                            {
                            }
                        }

                        Volatile.Write(ref bufferFrames, checked((int)bufferFrameCount));
                        PrimeRenderBuffer(renderClient, bufferFrameCount);
                        Check(CallAudioClientStart(audioClient), "IAudioClient.Start");
                        audioClientStarted = true;
                        RenderAudioClient(enumerator, audioClient, renderClient, audioEvent, bufferFrameCount, deviceId);
                        reconnectImmediately = true;
                    }
                    catch (Exception ex)
                    {
                        LastInitializationError = ex.Message;
                        if (!this.initializationSucceeded)
                        {
                            return;
                        }

                        if (!this.disposed && !string.Equals(lastReconnectError, ex.Message, StringComparison.Ordinal))
                        {
                            Debug.Log(DebugType.Error, "WASAPI output failed; reconnecting: " + ex.Message);
                        }

                        lastReconnectError = ex.Message;
                    }
                    finally
                    {
                        if (audioClientStarted)
                        {
                            _ = CallAudioClientStop(audioClient);
                        }

                        ReleaseComObject(renderClient);
                        ReleaseComObject(audioClient);
                        ReleaseComObject(device);
                        ReleaseComObject(enumerator);
                        if (audioEvent != IntPtr.Zero)
                        {
                            _ = Native.CloseHandle(audioEvent);
                        }
                    }

                    if (!this.disposed && !reconnectImmediately)
                    {
                        _ = this.shutdownRequested.Wait(ReconnectDelayMilliseconds);
                    }
                }
            }
            catch (Exception ex)
            {
                LastInitializationError = ex.Message;
                if (this.initializationSucceeded && !this.disposed)
                {
                    Debug.Log(DebugType.Error, "WASAPI output failed: " + ex.Message);
                }
            }
            finally
            {
                if (!this.initializationCompleted.IsSet)
                {
                    this.initializationCompleted.Set();
                }

                if (mmcssHandle != IntPtr.Zero)
                {
                    _ = Native.AvRevertMmThreadCharacteristics(mmcssHandle);
                }

                if (coInitializeResult >= 0)
                {
                    Native.CoUninitialize();
                }
            }
        }

        private static void CreateDeviceEnumerator(void** enumerator)
        {
            Guid enumeratorClassId = deviceEnumeratorClassId;
            Guid enumeratorInterfaceId = deviceEnumeratorInterfaceId;
            Check(Native.CoCreateInstance(&enumeratorClassId, null, ClsContextAll, &enumeratorInterfaceId, enumerator), "CoCreateInstance(MMDeviceEnumerator)");
        }

        private void InitializeAudioClient(void* enumerator, void** device, void** audioClient, void** renderClient, out IntPtr audioEvent, out uint bufferFrameCount, out string deviceId)
        {
            Check(CallGetDefaultAudioEndpoint(enumerator, RenderDataFlow, MultimediaRole, device), "IMMDeviceEnumerator.GetDefaultAudioEndpoint");
            deviceId = GetDeviceId(*device);
            Guid audioClientInterfaceId = WasapiAudioOutput.audioClientInterfaceId;
            Check(CallDeviceActivate(*device, &audioClientInterfaceId, ClsContextAll, audioClient), "IMMDevice.Activate(IAudioClient)");
            if (SampleRate == 0)
            {
                // Sources are created for the initial rate. Keep it stable across endpoint changes;
                // shared-mode WASAPI converts it to the new device mix format.
                WaveFormatEx* deviceMixFormat = null;
                Check(CallAudioClientGetMixFormat(*audioClient, &deviceMixFormat), "IAudioClient.GetMixFormat");
                try
                {
                    SampleRate = checked((int)deviceMixFormat->SamplesPerSec);
                }
                finally
                {
                    Native.CoTaskMemFree((IntPtr)deviceMixFormat);
                }
            }

            if (SampleRate <= 0)
            {
                throw new InvalidOperationException("WASAPI returned an invalid device sample rate.");
            }

            WaveFormatEx requestedFormat = new()
            {
                FormatTag = 1,
                Channels = Win32AudioEngine.Channels,
                SamplesPerSec = checked((uint)SampleRate),
                AvgBytesPerSec = checked((uint)(SampleRate * Win32AudioEngine.Channels * sizeof(short))),
                BlockAlign = Win32AudioEngine.Channels * sizeof(short),
                BitsPerSample = 16,
                Size = 0
            };
            uint streamFlags = StreamFlagsEventCallback | StreamFlagsAutoConvertPcm | StreamFlagsSrcDefaultQuality;
            Check(CallAudioClientInitialize(*audioClient, SharedMode, streamFlags, this.lowLatency ? LowLatencyRequestedBufferDuration : DefaultRequestedBufferDuration, 0, &requestedFormat, null), "IAudioClient.Initialize");
            audioEvent = Native.CreateEvent(IntPtr.Zero, false, false, null);
            if (audioEvent == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateEvent for WASAPI failed.");
            }

            Check(CallAudioClientSetEventHandle(*audioClient, audioEvent), "IAudioClient.SetEventHandle");
            uint actualBufferFrameCount = 0;
            Check(CallAudioClientGetBufferSize(*audioClient, &actualBufferFrameCount), "IAudioClient.GetBufferSize");
            bufferFrameCount = actualBufferFrameCount;
            if (bufferFrameCount == 0)
            {
                throw new InvalidOperationException("WASAPI returned an empty output buffer.");
            }

            Guid renderClientInterfaceId = audioRenderClientInterfaceId;
            Check(CallAudioClientGetService(*audioClient, &renderClientInterfaceId, renderClient), "IAudioClient.GetService(IAudioRenderClient)");
        }

        private void RenderAudioClient(void* enumerator, void* audioClient, void* renderClient, IntPtr audioEvent, uint bufferFrameCount, string deviceId)
        {
            long nextDeviceCheck = Environment.TickCount64 + DefaultDevicePollIntervalMilliseconds;
            while (!this.disposed)
            {
                uint waitResult = Native.WaitForSingleObject(audioEvent, DefaultDevicePollIntervalMilliseconds);
                long currentTick = Environment.TickCount64;
                if (currentTick >= nextDeviceCheck)
                {
                    if (HasDefaultAudioEndpointChanged(enumerator, deviceId))
                    {
                        return;
                    }

                    nextDeviceCheck = currentTick + DefaultDevicePollIntervalMilliseconds;
                }

                if (waitResult == WaitTimeout)
                {
                    continue;
                }

                if (waitResult != WaitObject0)
                {
                    throw new InvalidOperationException($"WaitForSingleObject failed: 0x{waitResult:X8}");
                }

                uint padding = 0;
                Check(CallAudioClientGetCurrentPadding(audioClient, &padding), "IAudioClient.GetCurrentPadding");
                uint availableFrames = bufferFrameCount > padding ? bufferFrameCount - padding : 0;
                if (availableFrames == 0)
                {
                    continue;
                }

                byte* output = null;
                Check(CallRenderClientGetBuffer(renderClient, availableFrames, &output), "IAudioRenderClient.GetBuffer");
                if (output == null)
                {
                    throw new InvalidOperationException("IAudioRenderClient.GetBuffer returned no buffer.");
                }

                Volatile.Write(ref lastPadding, checked((int)padding));
                this.fillAudio((IntPtr)output, checked((int)availableFrames * Win32AudioEngine.Channels));
                Check(CallRenderClientReleaseBuffer(renderClient, availableFrames, 0), "IAudioRenderClient.ReleaseBuffer");
            }
        }

        private static bool HasDefaultAudioEndpointChanged(void* enumerator, string expectedDeviceId)
        {
            void* currentDevice = null;
            int result = CallGetDefaultAudioEndpoint(enumerator, RenderDataFlow, MultimediaRole, &currentDevice);
            if (result < 0 || currentDevice == null)
            {
                return true;
            }

            try
            {
                return !string.Equals(GetDeviceId(currentDevice), expectedDeviceId, StringComparison.Ordinal);
            }
            catch (InvalidOperationException)
            {
                return true;
            }
            finally
            {
                ReleaseComObject(currentDevice);
            }
        }

        private static string GetDeviceId(void* device)
        {
            char* deviceId = null;
            Check(CallDeviceGetId(device, &deviceId), "IMMDevice.GetId");
            try
            {
                return Marshal.PtrToStringUni((IntPtr)deviceId) ?? string.Empty;
            }
            finally
            {
                Native.CoTaskMemFree((IntPtr)deviceId);
            }
        }

        private static void PrimeRenderBuffer(void* renderClient, uint bufferFrameCount)
        {
            byte* output = null;
            Check(CallRenderClientGetBuffer(renderClient, bufferFrameCount, &output), "IAudioRenderClient.GetBuffer");
            Check(CallRenderClientReleaseBuffer(renderClient, bufferFrameCount, BufferFlagsSilent), "IAudioRenderClient.ReleaseBuffer");
        }

        private static void Check(int result, string operation)
        {
            if (result < 0)
            {
                throw new InvalidOperationException($"{operation} failed: 0x{result:X8}");
            }
        }

        private static int CallGetDefaultAudioEndpoint(void* instance, int dataFlow, int role, void** device)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, int, int, void**, int>)vtable[4])(instance, dataFlow, role, device);
        }

        private static int CallDeviceActivate(void* instance, Guid* interfaceId, uint classContext, void** activatedInterface)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, Guid*, uint, void*, void**, int>)vtable[3])(instance, interfaceId, classContext, null, activatedInterface);
        }

        private static int CallDeviceGetId(void* instance, char** deviceId)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, char**, int>)vtable[5])(instance, deviceId);
        }

        private static int CallAudioClientInitialize(void* instance, int shareMode, uint streamFlags, long bufferDuration, long periodicity, WaveFormatEx* format, Guid* sessionGuid)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, int, uint, long, long, WaveFormatEx*, Guid*, int>)vtable[3])(instance, shareMode, streamFlags, bufferDuration, periodicity, format, sessionGuid);
        }

        private static int CallAudioClientGetBufferSize(void* instance, uint* frameCount)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, uint*, int>)vtable[4])(instance, frameCount);
        }

        private static int CallAudioClientGetCurrentPadding(void* instance, uint* frameCount)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, uint*, int>)vtable[6])(instance, frameCount);
        }

        private static int CallAudioClientGetMixFormat(void* instance, WaveFormatEx** format)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, WaveFormatEx**, int>)vtable[8])(instance, format);
        }

        private static int CallAudioClientStart(void* instance)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, int>)vtable[10])(instance);
        }

        private static int CallAudioClientStop(void* instance)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, int>)vtable[11])(instance);
        }

        private static int CallAudioClientSetEventHandle(void* instance, IntPtr eventHandle)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, IntPtr, int>)vtable[13])(instance, eventHandle);
        }

        private static int CallAudioClientGetService(void* instance, Guid* interfaceId, void** service)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)vtable[14])(instance, interfaceId, service);
        }

        private static int CallRenderClientGetBuffer(void* instance, uint frameCount, byte** buffer)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, uint, byte**, int>)vtable[3])(instance, frameCount, buffer);
        }

        private static int CallRenderClientReleaseBuffer(void* instance, uint frameCount, uint flags)
        {
            void** vtable = *(void***)instance;
            return ((delegate* unmanaged[Stdcall]<void*, uint, uint, int>)vtable[4])(instance, frameCount, flags);
        }

        private static void ReleaseComObject(void* instance)
        {
            if (instance == null)
            {
                return;
            }

            void** vtable = *(void***)instance;
            _ = ((delegate* unmanaged[Stdcall]<void*, uint>)vtable[2])(instance);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveFormatEx
        {
            public ushort FormatTag;
            public ushort Channels;
            public uint SamplesPerSec;
            public uint AvgBytesPerSec;
            public ushort BlockAlign;
            public ushort BitsPerSample;
            public ushort Size;
        }

        private static class Native
        {
            [DllImport("ole32.dll")]
            public static extern int CoInitializeEx(IntPtr reserved, uint coInit);
            [DllImport("ole32.dll")]
            public static extern void CoUninitialize();
            [DllImport("ole32.dll")]
            public static extern int CoCreateInstance(Guid* classId, void* outer, uint classContext, Guid* interfaceId, void** instance);
            [DllImport("ole32.dll")]
            public static extern void CoTaskMemFree(IntPtr memory);
            [DllImport("kernel32.dll", EntryPoint = "CreateEventW", CharSet = CharSet.Unicode)]
            public static extern IntPtr CreateEvent(IntPtr eventAttributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initialState, string name);
            [DllImport("kernel32.dll")]
            public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
            [DllImport("kernel32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool CloseHandle(IntPtr handle);
            [DllImport("avrt.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);
            [DllImport("avrt.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
        }
    }
}
