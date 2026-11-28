using System;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Android
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct SlDataLocatorAndroidSimpleBufferQueue
    {
        public uint LocatorType;
        public uint BufferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SlDataLocatorOutputMix
    {
        public uint LocatorType;
        public nint OutputMix;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SlDataFormatPcm
    {
        public uint FormatType;
        public uint ChannelCount;
        public uint SamplesPerSecond;
        public uint BitsPerSample;
        public uint ContainerSize;
        public uint ChannelMask;
        public uint Endianness;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SlDataSource
    {
        public nint Locator;
        public nint Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SlDataSink
    {
        public nint Locator;
        public nint Format;
    }

    /// <summary>
    /// Minimal bindings for Android's system OpenSL ES library. OpenSL ES interfaces
    /// are pointer-to-vtable handles, so only slCreateEngine is a flat P/Invoke.
    /// </summary>
    internal static unsafe partial class AndroidOpenSl
    {
        public const uint Success = 0;
        public const uint LocatorOutputMix = 0x00000004;
        public const uint LocatorAndroidSimpleBufferQueue = 0x800007BD;
        public const uint DataFormatPcm = 0x00000002;
        public const uint PcmSampleFormat16 = 0x00000010;
        public const uint SpeakerFrontLeft = 0x00000001;
        public const uint SpeakerFrontRight = 0x00000002;
        public const uint ByteOrderLittleEndian = 0x00000002;
        public const uint PlayStateStopped = 0x00000001;
        public const uint PlayStatePaused = 0x00000002;
        public const uint PlayStatePlaying = 0x00000003;
        private const int ObjectRealize = 0;
        private const int ObjectGetInterface = 3;
        private const int ObjectDestroy = 6;
        private const int EngineCreateAudioPlayer = 2;
        private const int EngineCreateOutputMix = 7;
        private const int PlaySetState = 0;
        private const int BufferQueueEnqueue = 0;
        private const int BufferQueueClear = 1;
        private const int BufferQueueRegisterCallback = 3;
        private const int ConfigurationSet = 0;
        private static readonly Lazy<InterfaceIds> interfaceIds = new(LoadInterfaceIds);
        public static nint EngineInterfaceId => interfaceIds.Value.Engine;
        public static nint PlayInterfaceId => interfaceIds.Value.Play;
        public static nint BufferQueueInterfaceId => interfaceIds.Value.BufferQueue;
        public static nint AndroidSimpleBufferQueueInterfaceId => interfaceIds.Value.AndroidSimpleBufferQueue;
        public static nint AndroidConfigurationInterfaceId => interfaceIds.Value.AndroidConfiguration;

        [LibraryImport("libOpenSLES.so", EntryPoint = "slCreateEngine")]
        private static partial uint SlCreateEngine(nint* engineObject, uint optionCount, void* options, uint interfaceCount, nint* interfaceIds, uint* interfaceRequired);
        public static uint CreateEngine(nint* engineObject)
        {
            return SlCreateEngine(engineObject, 0, null, 0, null, null);
        }

        public static uint Realize(nint objectInterface)
        {
            nint method = GetMethod(objectInterface, ObjectRealize);
            return ((delegate* unmanaged[Cdecl]<nint, uint, uint>)method)(objectInterface, 0);
        }

        public static uint GetEngineInterface(nint engineObject, nint* engineInterface)
        {
            return GetInterface(engineObject, EngineInterfaceId, engineInterface);
        }

        public static uint GetPlayInterface(nint playerObject, nint* playInterface)
        {
            return GetInterface(playerObject, PlayInterfaceId, playInterface);
        }

        public static uint GetBufferQueueInterface(nint playerObject, nint* bufferQueueInterface)
        {
            return GetInterface(playerObject, AndroidSimpleBufferQueueInterfaceId, bufferQueueInterface);
        }

        public static uint GetConfigurationInterface(nint playerObject, nint* configurationInterface)
        {
            return GetInterface(playerObject, AndroidConfigurationInterfaceId, configurationInterface);
        }

        public static uint CreateOutputMix(nint engineInterface, nint* outputMixObject)
        {
            nint method = GetMethod(engineInterface, EngineCreateOutputMix);
            return ((delegate* unmanaged[Cdecl]<nint, nint*, uint, nint*, uint*, uint>)method)(engineInterface, outputMixObject, 0, null, null);
        }

        public static uint CreateAudioPlayer(nint engineInterface, nint* playerObject, SlDataSource* audioSource, SlDataSink* audioSink)
        {
            nint* requestedInterfaces = stackalloc nint[2]
            {
                AndroidSimpleBufferQueueInterfaceId,
                AndroidConfigurationInterfaceId
            };
            uint* requiredInterfaces = stackalloc uint[2]
            {
                1,
                1
            };
            nint method = GetMethod(engineInterface, EngineCreateAudioPlayer);
            return ((delegate* unmanaged[Cdecl]<nint, nint*, SlDataSource*, SlDataSink*, uint, nint*, uint*, uint>)method)(engineInterface, playerObject, audioSource, audioSink, 2, requestedInterfaces, requiredInterfaces);
        }

        public static uint ConfigureMediaOutput(nint configurationInterface, bool supportsPerformanceMode)
        {
            nint method = GetMethod(configurationInterface, ConfigurationSet);
            delegate* unmanaged[Cdecl]<nint, byte*, void*, uint, uint> setConfiguration = (delegate* unmanaged[Cdecl]<nint, byte*, void*, uint, uint>)method;
            ReadOnlySpan<byte> streamTypeKey = "androidPlaybackStreamType\0"u8;
            int streamTypeMedia = 3;
            fixed (byte* key = streamTypeKey)
            {
                uint result = setConfiguration(configurationInterface, key, &streamTypeMedia, sizeof(int));
                if (result != Success)
                {
                    return result;
                }
            }

            if (!supportsPerformanceMode)
            {
                return Success;
            }

            ReadOnlySpan<byte> performanceModeKey = "androidPerformanceMode\0"u8;
            uint performanceModeNone = 0;
            fixed (byte* key = performanceModeKey)
            {
                return setConfiguration(configurationInterface, key, &performanceModeNone, sizeof(uint));
            }
        }

        public static uint SetPlayState(nint playInterface, uint state)
        {
            nint method = GetMethod(playInterface, PlaySetState);
            return ((delegate* unmanaged[Cdecl]<nint, uint, uint>)method)(playInterface, state);
        }

        public static uint RegisterBufferQueueCallback(nint bufferQueueInterface, delegate* unmanaged[Cdecl]<nint, void*, void> callback, void* context)
        {
            nint method = GetMethod(bufferQueueInterface, BufferQueueRegisterCallback);
            return ((delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, void*, void>, void*, uint>)method)(bufferQueueInterface, callback, context);
        }

        public static uint Enqueue(nint bufferQueueInterface, void* buffer, uint byteCount)
        {
            nint method = GetMethod(bufferQueueInterface, BufferQueueEnqueue);
            return ((delegate* unmanaged[Cdecl]<nint, void*, uint, uint>)method)(bufferQueueInterface, buffer, byteCount);
        }

        public static uint ClearBufferQueue(nint bufferQueueInterface)
        {
            nint method = GetMethod(bufferQueueInterface, BufferQueueClear);
            return ((delegate* unmanaged[Cdecl]<nint, uint>)method)(bufferQueueInterface);
        }

        public static void Destroy(nint objectInterface)
        {
            if (objectInterface == 0)
            {
                return;
            }

            nint method = GetMethod(objectInterface, ObjectDestroy);
            ((delegate* unmanaged[Cdecl]<nint, void>)method)(objectInterface);
        }

        private static uint GetInterface(nint objectInterface, nint interfaceId, nint* destinationInterface)
        {
            nint method = GetMethod(objectInterface, ObjectGetInterface);
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint*, uint>)method)(objectInterface, interfaceId, destinationInterface);
        }

        private static nint GetMethod(nint interfaceHandle, int methodIndex)
        {
            nint vtable = *(nint*)interfaceHandle;
            return ((nint*)vtable)[methodIndex];
        }

        private static InterfaceIds LoadInterfaceIds()
        {
            nint libraryHandle = NativeLibrary.Load("libOpenSLES.so");
            return new InterfaceIds(libraryHandle, LoadInterfaceId(libraryHandle, "SL_IID_ENGINE"), LoadInterfaceId(libraryHandle, "SL_IID_PLAY"), LoadInterfaceId(libraryHandle, "SL_IID_BUFFERQUEUE"), LoadInterfaceId(libraryHandle, "SL_IID_ANDROIDSIMPLEBUFFERQUEUE"), LoadInterfaceId(libraryHandle, "SL_IID_ANDROIDCONFIGURATION"));
        }

        private static nint LoadInterfaceId(nint libraryHandle, string symbolName)
        {
            nint symbolAddress = NativeLibrary.GetExport(libraryHandle, symbolName);
            return *(nint*)symbolAddress;
        }

        private readonly struct InterfaceIds
        {
            public InterfaceIds(nint libraryHandle, nint engine, nint play, nint bufferQueue, nint androidSimpleBufferQueue, nint androidConfiguration)
            {
                LibraryHandle = libraryHandle;
                Engine = engine;
                Play = play;
                BufferQueue = bufferQueue;
                AndroidSimpleBufferQueue = androidSimpleBufferQueue;
                AndroidConfiguration = androidConfiguration;
            }

            public nint LibraryHandle { get; }
            public nint Engine { get; }
            public nint Play { get; }
            public nint BufferQueue { get; }
            public nint AndroidSimpleBufferQueue { get; }
            public nint AndroidConfiguration { get; }
        }
    }
}
