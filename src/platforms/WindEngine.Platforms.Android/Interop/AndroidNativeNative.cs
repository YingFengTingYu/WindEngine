using System;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Android
{
#pragma warning disable CS0649
    internal struct ANativeWindow
    {
    }

    internal struct AAudioStreamBuilder
    {
    }

    internal struct AAudioStream
    {
    }

    internal enum AndroidLogPriority
    {
        Debug = 3,
        Info = 4,
        Warn = 5,
        Error = 6,
        Fatal = 7
    }

    internal enum AAudioResult
    {
        Ok = 0,
        Disconnected = -899
    }

    internal enum AAudioDirection
    {
        Output = 0
    }

    internal enum AAudioFormat
    {
        PcmI16 = 1
    }

    internal enum AAudioSharingMode
    {
        Exclusive = 0,
        Shared = 1
    }

    internal enum AAudioPerformanceMode
    {
        None = 10,
        LowLatency = 12
    }

    internal enum AAudioUsage
    {
        Media = 1,
        Game = 14
    }

    internal enum AAudioContentType
    {
        Music = 2
    }

    internal enum AAudioAllowedCapturePolicy
    {
        All = 1
    }

    internal enum AAudioDataCallbackResult
    {
        Continue = 0,
        Stop = 1
    }

    internal enum AAudioStreamState
    {
        Uninitialized = 0,
        Unknown = 1,
        Open = 2,
        Starting = 3,
        Started = 4,
        Pausing = 5,
        Paused = 6,
        Flushing = 7,
        Flushed = 8,
        Stopping = 9,
        Stopped = 10,
        Closing = 11,
        Closed = 12,
        Disconnected = 13
    }

    internal static partial class AndroidLog
    {
        public static void Debug(string tag, string message)
        {
            _ = Write(AndroidLogPriority.Debug, tag, message);
        }

        public static void Info(string tag, string message)
        {
            _ = Write(AndroidLogPriority.Info, tag, message);
        }

        public static void Error(string tag, string message)
        {
            _ = Write(AndroidLogPriority.Error, tag, message);
        }

        [LibraryImport("liblog.so", EntryPoint = "__android_log_write", StringMarshalling = StringMarshalling.Utf8)]
        private static partial int Write(AndroidLogPriority priority, string tag, string message);
    }

    internal static unsafe partial class AndroidWindow
    {
        [LibraryImport("libandroid.so")]
        public static partial ANativeWindow* ANativeWindow_fromSurface(nint env, nint surface);
        [LibraryImport("libandroid.so")]
        public static partial void ANativeWindow_release(ANativeWindow* window);
        [LibraryImport("libandroid.so")]
        public static partial int ANativeWindow_getWidth(ANativeWindow* window);
        [LibraryImport("libandroid.so")]
        public static partial int ANativeWindow_getHeight(ANativeWindow* window);
        [LibraryImport("libandroid.so")]
        public static partial int ANativeWindow_setBuffersGeometry(ANativeWindow* window, int width, int height, int format);
    }

    internal static unsafe partial class AAudio
    {
        [LibraryImport("libaaudio.so")]
        public static partial int AAudio_createStreamBuilder(AAudioStreamBuilder** builder);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStreamBuilder_delete(AAudioStreamBuilder* builder);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setDirection(AAudioStreamBuilder* builder, AAudioDirection direction);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setSharingMode(AAudioStreamBuilder* builder, AAudioSharingMode sharingMode);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setPerformanceMode(AAudioStreamBuilder* builder, AAudioPerformanceMode performanceMode);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setUsage(AAudioStreamBuilder* builder, AAudioUsage usage);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setContentType(AAudioStreamBuilder* builder, AAudioContentType contentType);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setAllowedCapturePolicy(AAudioStreamBuilder* builder, AAudioAllowedCapturePolicy capturePolicy);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setSampleRate(AAudioStreamBuilder* builder, int sampleRate);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setChannelCount(AAudioStreamBuilder* builder, int channelCount);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setFormat(AAudioStreamBuilder* builder, AAudioFormat format);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setFramesPerDataCallback(AAudioStreamBuilder* builder, int framesPerDataCallback);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setDataCallback(AAudioStreamBuilder* builder, delegate* unmanaged[Cdecl]<AAudioStream*, void*, void*, int, AAudioDataCallbackResult> callback, void* userData);
        [LibraryImport("libaaudio.so")]
        public static partial void AAudioStreamBuilder_setErrorCallback(AAudioStreamBuilder* builder, delegate* unmanaged[Cdecl]<AAudioStream*, void*, int, void> callback, void* userData);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStreamBuilder_openStream(AAudioStreamBuilder* builder, AAudioStream** stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_getFramesPerBurst(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial AAudioStreamState AAudioStream_getState(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_getSampleRate(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial AAudioSharingMode AAudioStream_getSharingMode(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial AAudioPerformanceMode AAudioStream_getPerformanceMode(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial AAudioUsage AAudioStream_getUsage(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial AAudioContentType AAudioStream_getContentType(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial AAudioAllowedCapturePolicy AAudioStream_getAllowedCapturePolicy(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_getBufferCapacityInFrames(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_getBufferSizeInFrames(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_getXRunCount(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_setBufferSizeInFrames(AAudioStream* stream, int numFrames);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_requestStart(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_requestPause(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_requestStop(AAudioStream* stream);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_write(AAudioStream* stream, void* buffer, int numFrames, long timeoutNanoseconds);
        [LibraryImport("libaaudio.so")]
        public static partial int AAudioStream_close(AAudioStream* stream);
    }
}
#pragma warning restore CS0649
