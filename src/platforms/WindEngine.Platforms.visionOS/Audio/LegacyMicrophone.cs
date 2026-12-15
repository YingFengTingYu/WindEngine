using WindEngine.Audio.Devices;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace WindEngine.Platforms.iOS.Legacy.Audio
{
    internal static class LegacyMicrophone
    {
        internal static async Task<IMicrophoneCapture> OpenAsync()
        {
            int allowed = await RequestPermission().ConfigureAwait(false);
            if (allowed < 0) throw new InvalidOperationException("Set NSMicrophoneUsageDescription in Info.plist.");
            if (allowed == 0) throw new UnauthorizedAccessException("Microphone access denied.");
            if (WindLegacy_SetRecording(1) == 0) throw new IOException("Cannot enable recording.");
            return new AppleInputQueue(() => WindLegacy_SetRecording(0));
        }

        private static unsafe Task<int> RequestPermission()
        {
            var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = GCHandle.Alloc(done);
            try { WindLegacy_RequestRecording(GCHandle.ToIntPtr(handle), &Complete); }
            catch { handle.Free(); throw; }
            return done.Task;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Complete(nint data, int granted)
        {
            var handle = GCHandle.FromIntPtr(data);
            var done = (TaskCompletionSource<int>)handle.Target!;
            handle.Free();
            done.TrySetResult(granted);
        }

        [DllImport("__Internal")] private static extern unsafe void WindLegacy_RequestRecording(nint data, delegate* unmanaged[Cdecl]<nint, int, void> reply);
        [DllImport("__Internal")] private static extern int WindLegacy_SetRecording(int enabled);
    }
}
