using WindEngine.Audio.Devices;
using AVFoundation;
using Foundation;

namespace WindEngine.Platforms.tvOS.Audio
{
    internal static class AppleMicrophone
    {
        internal static async Task<IMicrophoneCapture> OpenAsync()
        {
            if (!OperatingSystem.IsTvOSVersionAtLeast(17)) throw new PlatformNotSupportedException("Microphone capture requires tvOS 17 and a connected input.");
            if (string.IsNullOrWhiteSpace(NSBundle.MainBundle.ObjectForInfoDictionary("NSMicrophoneUsageDescription")?.ToString()))
                throw new InvalidOperationException("Set NSMicrophoneUsageDescription in the game's Info.plist.");
            if (!await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Audio).ConfigureAwait(false))
                throw new UnauthorizedAccessException("Microphone access denied.");
            var session = AVAudioSession.SharedInstance();
            string previous = session.Category;
            var options = session.CategoryOptions;
            if (!session.SetCategory(AVAudioSession.CategoryPlayAndRecord, AVAudioSessionCategoryOptions.MixWithOthers, out NSError? categoryError))
                throw new IOException(categoryError?.LocalizedDescription ?? "Cannot enable recording.");
            void Restore() => session.SetCategory(previous, options, out _);
            if (!session.SetActive(true, out NSError? error))
            {
                Restore();
                throw new IOException(error?.LocalizedDescription ?? "Cannot activate recording.");
            }
            return new AppleInputQueue(Restore);
        }
    }
}
