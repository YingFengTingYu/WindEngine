using AVFoundation;
using Foundation;
using WindEngine.Audio.Devices;

namespace WindEngine.Platforms.visionOS.Audio;

internal static class LegacyMicrophone
{
    internal static async Task<IMicrophoneCapture> OpenAsync()
    {
        if (NSBundle.MainBundle.ObjectForInfoDictionary("NSMicrophoneUsageDescription") is not NSString reason ||
            string.IsNullOrWhiteSpace(reason.ToString()))
            throw new InvalidOperationException("Set NSMicrophoneUsageDescription in Info.plist.");

        var permission = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        AVAudioApplication.RequestRecordPermission(granted => permission.TrySetResult(granted));
        if (!await permission.Task.ConfigureAwait(false)) throw new UnauthorizedAccessException("Microphone access denied.");
        return new AppleInputQueue();
    }
}
