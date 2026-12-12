using WindEngine.Audio.Devices;
using AVFoundation;
using Foundation;

namespace WindEngine.Platforms.macOS.Audio
{
    internal static class AppleMicrophone
    {
        internal static async Task<IMicrophoneCapture> OpenAsync()
        {
            if (string.IsNullOrWhiteSpace(NSBundle.MainBundle.ObjectForInfoDictionary("NSMicrophoneUsageDescription")?.ToString()))
                throw new InvalidOperationException("Set NSMicrophoneUsageDescription in the game's Info.plist.");
            if (!await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Audio).ConfigureAwait(false))
                throw new UnauthorizedAccessException("Microphone access denied.");
            return new AppleInputQueue(static () => { });
        }
    }
}
