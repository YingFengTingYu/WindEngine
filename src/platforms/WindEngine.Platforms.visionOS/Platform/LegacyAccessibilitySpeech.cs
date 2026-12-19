using AVFoundation;
using Foundation;
using UIKit;

namespace WindEngine.Platforms.visionOS.Platform;

internal static class LegacyAccessibilitySpeech
{
    private static readonly Lazy<Task<IReadOnlyList<AccessibilityVoice>>> catalog = new(LoadVoicesAsync);
    internal static bool IsSupported => catalog.Value.IsCompletedSuccessfully && catalog.Value.Result.Count > 0;
    internal static Task<IReadOnlyList<AccessibilityVoice>> GetVoicesAsync() => catalog.Value;
    internal static IAccessibilityOutput CreateOutput() => IsSupported
        ? new ThreadedAccessibilityOutput(() => new SpeechVoice()) : UnsupportedAccessibilityOutput.Instance;

    private static async Task<IReadOnlyList<AccessibilityVoice>> LoadVoicesAsync()
    {
        List<AccessibilityVoice> voices = [];
        await MainThread.InvokeAsync(() =>
        {
            foreach (var voice in AVSpeechSynthesisVoice.GetSpeechVoices())
                voices.Add(new(voice.Identifier, voice.Name, voice.Language, (int)voice.Quality));
        }).ConfigureAwait(false);
        return voices;
    }

    private sealed class SpeechVoice : MainThreadSpeechVoice
    {
        private AVSpeechSynthesizer? synth;
        private SpeechCompletion? listener;
        private AVSpeechUtterance? current;
        private long request;

        internal SpeechVoice() : base(action => _ = MainThread.InvokeAsync(action)) => Initialize();

        protected override void InitializeOnHost()
        {
            listener = new SpeechCompletion(Complete);
            synth = new AVSpeechSynthesizer { Delegate = listener };
            Ready();
        }

        private void Complete(AVSpeechUtterance utterance)
        {
            if (current?.Handle != utterance.Handle) return;
            current = null;
            Finished(request);
        }

        protected override void SpeakOnHost(string text, AccessibilitySpeechSettings settings, long requestId)
        {
            var utterance = AVSpeechUtterance.FromString(text);
            var voice = string.IsNullOrEmpty(settings.VoiceId) ? null : AVSpeechSynthesisVoice.FromIdentifier(settings.VoiceId);
            utterance.Voice = voice ?? AVSpeechSynthesisVoice.FromLanguage(settings.Language);
            utterance.Volume = Math.Clamp(settings.Volume / 100f, 0, 1);
            utterance.Rate = Math.Clamp(AVFAudioConstants.AVSpeechUtteranceDefaultSpeechRate * MathF.Pow(2, settings.Rate / 10f),
                AVFAudioConstants.AVSpeechUtteranceMinimumSpeechRate, AVFAudioConstants.AVSpeechUtteranceMaximumSpeechRate);
            current = utterance;
            request = requestId;
            synth!.SpeakUtterance(utterance);
        }

        protected override void StopOnHost()
        {
            current = null;
            synth?.StopSpeaking(AVSpeechBoundary.Immediate);
        }

        protected override void DisposeOnHost()
        {
            StopOnHost();
            if (synth != null) synth.Delegate = null;
            synth?.Dispose();
            listener?.Dispose();
            synth = null;
            listener = null;
        }
    }
}

[Register("WindSpeechCompletion")]
public sealed class SpeechCompletion : AVSpeechSynthesizerDelegate
{
    private readonly Action<AVSpeechUtterance> complete;
    internal SpeechCompletion(Action<AVSpeechUtterance> complete) => this.complete = complete;
    public override void DidFinishSpeechUtterance(AVSpeechSynthesizer sender, AVSpeechUtterance utterance) => complete(utterance);
    public override void DidCancelSpeechUtterance(AVSpeechSynthesizer sender, AVSpeechUtterance utterance) => complete(utterance);
}
