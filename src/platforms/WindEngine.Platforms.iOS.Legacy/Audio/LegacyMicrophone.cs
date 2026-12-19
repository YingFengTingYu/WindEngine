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
            if (!ManagedHost.ConfigureAudio(true)) throw new IOException("Cannot enable recording.");
            return new AppleInputQueue(() => ManagedHost.ConfigureAudio(false));
        }

        private static unsafe Task<int> RequestPermission()
        {
            var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = GCHandle.Alloc(done);
            try
            {
                using var pool = new AutoreleasePool();
                nint key = ObjC.String("NSMicrophoneUsageDescription");
                if (NSString.Length(NSBundle.ObjectForInfoDictionaryKey(NSBundle.MainBundle(), key)) == 0)
                {
                    handle.Free();
                    return Task.FromResult(-1);
                }
                AVAudioSession.RequestRecordPermission(AVAudioSession.SharedInstance(),
                    LegacyPermissionBlock(GCHandle.ToIntPtr(handle), &Complete));
            }
            catch { handle.Free(); throw; }
            return done.Task;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Complete(nint data, byte granted)
        {
            var handle = GCHandle.FromIntPtr(data);
            var done = (TaskCompletionSource<int>)handle.Target!;
            handle.Free();
            done.TrySetResult(granted);
        }

    }
}
