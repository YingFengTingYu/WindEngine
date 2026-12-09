using AVFoundation;
using CoreFoundation;
using WindEngine;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace WindEngine.Platforms;

internal static class AppleAccessibilitySpeech
{
    private static readonly Lazy<Task<IReadOnlyList<AccessibilityVoice>>> catalog = new(LoadVoicesAsync);
    internal static bool IsSupported => (OperatingSystem.IsIOSVersionAtLeast(7) || OperatingSystem.IsMacOSVersionAtLeast(10, 14) || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsTvOS()) &&
        catalog.Value.IsCompletedSuccessfully && catalog.Value.Result.Count > 0;
    internal static IAccessibilityOutput CreateOutput() => IsSupported
        ? new ThreadedAccessibilityOutput(() => new SpeechVoice()) : UnsupportedAccessibilityOutput.Instance;

    internal static Task<IReadOnlyList<AccessibilityVoice>> GetVoicesAsync() => catalog.Value;

    private static Task<IReadOnlyList<AccessibilityVoice>> LoadVoicesAsync()
    {
        TaskCompletionSource<IReadOnlyList<AccessibilityVoice>> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            try
            {
                List<AccessibilityVoice> voices = new();
                foreach (AVSpeechSynthesisVoice voice in AVSpeechSynthesisVoice.GetSpeechVoices())
                {
                    voices.Add(new(voice.Identifier, voice.Name, voice.Language, (int)voice.Quality));
                    voice.Dispose();
                }
                completion.SetResult(voices);
            }
            catch { completion.SetResult(Array.Empty<AccessibilityVoice>()); }
        });
        return completion.Task;
    }

    private sealed class SpeechVoice : MainThreadSpeechVoice
    {
        private AVSpeechSynthesizer? synthesizer;
        private readonly Dictionary<nint, (AVSpeechUtterance Utterance, long Id)> utterances = new();

        internal SpeechVoice() : base(action => DispatchQueue.MainQueue.DispatchAsync(action)) { Initialize(); }

        protected override void InitializeOnHost()
        {
            synthesizer = new AVSpeechSynthesizer();
            synthesizer.DidFinishSpeechUtterance += Completed;
            synthesizer.DidCancelSpeechUtterance += Completed;
            Ready();
        }

        protected override void SpeakOnHost(string text, AccessibilitySpeechSettings settings, long requestId)
        {
            AVSpeechUtterance utterance = new(text)
            {
                Volume = settings.Volume / 100f,
                Rate = Math.Clamp(AVSpeechUtterance.DefaultSpeechRate * (float)Math.Pow(2, settings.Rate / 10d),
                    AVSpeechUtterance.MinimumSpeechRate, AVSpeechUtterance.MaximumSpeechRate)
            };
            using AVSpeechSynthesisVoice? voice = (string.IsNullOrEmpty(settings.VoiceId) ? null : AVSpeechSynthesisVoice.FromIdentifier(settings.VoiceId))
                ?? AVSpeechSynthesisVoice.FromLanguage(settings.Language);
            if (voice != null) { utterance.Voice = voice; }
            utterances[(nint)utterance.Handle] = (utterance, requestId);
            synthesizer!.SpeakUtterance(utterance);
        }

        private void Completed(object? sender, AVSpeechSynthesizerUteranceEventArgs args)
        {
            if (utterances.Remove((nint)args.Utterance.Handle, out (AVSpeechUtterance Utterance, long Id) current))
            {
                current.Utterance.Dispose();
                Finished(current.Id);
            }
        }

        protected override void StopOnHost()
        {
            synthesizer?.StopSpeaking(AVSpeechBoundary.Immediate);
            foreach ((AVSpeechUtterance utterance, long _) in utterances.Values) { utterance.Dispose(); }
            utterances.Clear();
        }

        protected override void DisposeOnHost()
        {
            if (synthesizer == null) { return; }
            synthesizer.DidFinishSpeechUtterance -= Completed;
            synthesizer.DidCancelSpeechUtterance -= Completed;
            synthesizer.Dispose();
            synthesizer = null;
        }
    }
}