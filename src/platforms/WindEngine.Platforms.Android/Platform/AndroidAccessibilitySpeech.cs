using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Speech.Tts;
using System.Globalization;

namespace WindEngine.Platforms.Android
{
    internal static class AndroidAccessibilitySpeech
    {
        private static readonly Lazy<bool> hasEngine = new(ProbeEngine);
        private static readonly Lazy<Task<IReadOnlyList<AccessibilityVoice>>> catalog = new(LoadVoicesAsync);
        private static readonly Handler main = new(Looper.MainLooper);
        private static int unavailable;

        internal static bool IsSupported => Volatile.Read(ref unavailable) == 0 && hasEngine.Value &&
            catalog.Value.IsCompletedSuccessfully && catalog.Value.Result.Count > 0;
        internal static IAccessibilityOutput CreateOutput() => IsSupported
            ? new ThreadedAccessibilityOutput(() => new SpeechVoice()) : UnsupportedAccessibilityOutput.Instance;

        private static bool ProbeEngine()
        {
            try
            {
                using Intent intent = new("android.intent.action.TTS_SERVICE");
                return global::Android.App.Application.Context.PackageManager.QueryIntentServices(intent, PackageInfoFlags.MatchAll)?.Count > 0;
            }
            catch { return false; }
        }

        internal static Task<IReadOnlyList<AccessibilityVoice>> GetVoicesAsync() => catalog.Value;

        private static async Task<IReadOnlyList<AccessibilityVoice>> LoadVoicesAsync()
        {
            if (!hasEngine.Value) { return Array.Empty<AccessibilityVoice>(); }
            using SpeechVoice voice = new();
            try { return await voice.Catalog.WaitAsync(TimeSpan.FromSeconds(15)); }
            catch { Interlocked.Exchange(ref unavailable, 1); return Array.Empty<AccessibilityVoice>(); }
        }

        private sealed class SpeechVoice : MainThreadSpeechVoice
        {
            private readonly TaskCompletionSource<IReadOnlyList<AccessibilityVoice>> catalog = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private TextToSpeech engine;
            private InitListener initListener;
            private ProgressListener progressListener;
            private List<Voice> voices = new();
            internal Task<IReadOnlyList<AccessibilityVoice>> Catalog => catalog.Task;

            internal SpeechVoice() : base(action => main.Post(action)) { Initialize(); }

            protected override void InitializeOnHost()
            {
                initListener = new InitListener(status => Dispatch(() => Initialized(status)));
                engine = new TextToSpeech(global::Android.App.Application.Context, initListener);
            }

            private void Initialized(OperationResult status)
            {
                if (IsClosed) { return; }
                if (status != OperationResult.Success)
                {
                    Interlocked.Exchange(ref unavailable, 1);
                    catalog.TrySetResult(Array.Empty<AccessibilityVoice>());
                    Unavailable();
                    return;
                }
                foreach (Voice voice in engine.Voices ?? Array.Empty<Voice>())
                {
                    if (!voice.IsNetworkConnectionRequired && voice.Features?.Contains(TextToSpeech.Engine.KeyFeatureNotInstalled) != true)
                    {
                        voices.Add(voice);
                    }
                    else { voice.Dispose(); }
                }
                if (voices.Count == 0)
                {
                    Interlocked.Exchange(ref unavailable, 1);
                    catalog.TrySetResult(Array.Empty<AccessibilityVoice>());
                    Unavailable();
                    return;
                }
                progressListener = new ProgressListener(id =>
                {
                    if (long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long request)) { Finished(request); }
                });
                engine.SetOnUtteranceProgressListener(progressListener);
                catalog.TrySetResult(voices.Select(voice => new AccessibilityVoice(VoiceId(voice), voice.Name, voice.Locale?.ToLanguageTag() ?? string.Empty)).ToArray());
                Ready();
            }

            private string VoiceId(Voice voice) => (engine.DefaultEngine ?? "android") + ":" + voice.Name;

            protected override void SpeakOnHost(string text, AccessibilitySpeechSettings settings, long requestId)
            {
                Voice selected = voices.Find(voice => VoiceId(voice) == settings.VoiceId)
                    ?? voices.FirstOrDefault(voice => string.Equals(voice.Locale?.ToLanguageTag(), settings.Language, StringComparison.OrdinalIgnoreCase))
                    ?? voices.FirstOrDefault(voice => string.Equals(voice.Locale?.Language, settings.Language.Split('-')[0], StringComparison.OrdinalIgnoreCase))
                    ?? voices[0];
                engine.SetVoice(selected);
                engine.SetSpeechRate((float)Math.Pow(2, settings.Rate / 10d));
                using Bundle parameters = new();
                parameters.PutFloat(TextToSpeech.Engine.KeyParamVolume, settings.Volume / 100f);
                if (engine.Speak(text, QueueMode.Flush, parameters, requestId.ToString(CultureInfo.InvariantCulture)) != OperationResult.Success)
                {
                    Finished(requestId);
                }
            }

            protected override void StopOnHost() { engine?.Stop(); }

            protected override void DisposeOnHost()
            {
                engine?.SetOnUtteranceProgressListener(null);
                engine?.Shutdown();
                engine?.Dispose();
                engine = null;
                progressListener?.Dispose();
                initListener?.Dispose();
                foreach (Voice voice in voices) { voice.Dispose(); }
                voices.Clear();
                catalog.TrySetResult(Array.Empty<AccessibilityVoice>());
            }
        }

        private sealed class InitListener(Action<OperationResult> initialized) : Java.Lang.Object, TextToSpeech.IOnInitListener
        {
            public void OnInit(OperationResult status) => initialized(status);
        }

        private sealed class ProgressListener(Action<string> finished) : UtteranceProgressListener
        {
            public override void OnStart(string utteranceId) { }
            public override void OnDone(string utteranceId) => finished(utteranceId);
            public override void OnError(string utteranceId) => finished(utteranceId);
            public override void OnError(string utteranceId, TextToSpeechError errorCode) => finished(utteranceId);
            public override void OnStop(string utteranceId, bool interrupted) => finished(utteranceId);
        }
    }
}