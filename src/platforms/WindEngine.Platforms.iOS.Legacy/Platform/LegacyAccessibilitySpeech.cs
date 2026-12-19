using Voice = Legacy.AVSpeechSynthesisVoice;
using Synth = Legacy.AVSpeechSynthesizer;
using Utterance = Legacy.AVSpeechUtterance;

namespace WindEngine.Platforms.iOS.Legacy;

internal static unsafe class LegacyAccessibilitySpeech
{
    static readonly Lazy<Task<IReadOnlyList<AccessibilityVoice>>> catalog = new(LoadVoicesAsync);
    internal static bool IsSupported => catalog.Value.IsCompletedSuccessfully && catalog.Value.Result.Count > 0;
    internal static Task<IReadOnlyList<AccessibilityVoice>> GetVoicesAsync() => catalog.Value;
    internal static IAccessibilityOutput CreateOutput() => IsSupported
        ? new ThreadedAccessibilityOutput(() => new SpeechVoice()) : UnsupportedAccessibilityOutput.Instance;

    static string Identifier(nint voice) => Responds(voice, "identifier") ?
        ObjC.Text(Voice.Identifier(voice)) ?? "" : "language:" + ObjC.Text(Voice.Language(voice));

    static Task<IReadOnlyList<AccessibilityVoice>> LoadVoicesAsync()
    {
        TaskCompletionSource<IReadOnlyList<AccessibilityVoice>> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ManagedHost.OnMain(() =>
        {
            try
            {
                using var pool = new AutoreleasePool();
                List<AccessibilityVoice> voices = [];
                nint all = Voice.SpeechVoices();
                for (nuint i = 0, n = NSArray.Count(all); i < n; i++)
                {
                    var voice = NSArray.ObjectAtIndex(all, i);
                    var lang = Voice.Language(voice);
                    var name = Responds(voice, "name") ? Voice.Name(voice) :
                        NSLocale.DisplayNameForKey(NSLocale.CurrentLocale(), Field("NSLocaleIdentifier"), lang);
                    voices.Add(new(Identifier(voice), ObjC.Text(name) ?? ObjC.Text(lang) ?? "", ObjC.Text(lang) ?? "",
                        Responds(voice, "quality") ? (int)Voice.Quality(voice) : 0));
                }
                done.SetResult(voices);
            }
            catch (Exception) { done.SetResult([]); }
        });
        return done.Task;
    }

    sealed class SpeechVoice : MainThreadSpeechVoice, IAccessibilitySpeechVoice
    {
        static readonly Dictionary<nint, SpeechVoice> sessions = [];
        static nint receiver;
        nint synth, active;
        long request, completed;
        int updatePending;
        internal SpeechVoice() : base(ManagedHost.OnMain) { Initialize(); }

        [UnmanagedCallersOnly]
        static void Complete(nint self, nint cmd, nint owner, nint utterance)
        {
            try
            {
                if (!sessions.TryGetValue(owner, out var voice) || voice.active != utterance) return;
                voice.completed = voice.request;
                voice.active = 0;
                voice.request = 0;
                NSObject.Release(utterance);
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
        }
        protected override void InitializeOnHost()
        {
            if (receiver == 0)
            {
                var imp = (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&Complete;
                Register("WindSpeechDelegate", "NSObject", ["AVSpeechSynthesizerDelegate"],
                    ("speechSynthesizer:didFinishSpeechUtterance:", imp, "v@:@@"),
                    ("speechSynthesizer:didCancelSpeechUtterance:", imp, "v@:@@"));
                receiver = New("WindSpeechDelegate");
            }
            synth = New("AVSpeechSynthesizer");
            if (synth == 0) { Unavailable(); return; }
            Synth.SetDelegate(synth, receiver);
            sessions[synth] = this;
            Ready();
        }
        public void Update()
        {
            if (!IsSpeaking || Interlocked.Exchange(ref updatePending, 1) != 0) return;
            Dispatch(() =>
            {
                try { if (synth != 0) Finished(completed); }
                finally { updatePending = 0; }
            });
        }
        protected override void SpeakOnHost(string text, AccessibilitySpeechSettings settings, long requestId)
        {
            if (synth == 0) { Unavailable(); return; }
            using var pool = new AutoreleasePool();
            try
            {
                StopOnHost();
                nint chosen = 0, all = Voice.SpeechVoices();
                for (nuint i = 0, n = NSArray.Count(all); i < n; i++)
                {
                    var voice = NSArray.ObjectAtIndex(all, i);
                    if (Identifier(voice) == settings.VoiceId) { chosen = voice; break; }
                }
                active = Utterance.InitWithString(Alloc("AVSpeechUtterance"), ObjC.String(text));
                if (active == 0) { Unavailable(); return; }
                Utterance.SetVoice(active, chosen != 0 ? chosen : Voice.VoiceWithLanguage(ObjC.String(settings.Language)));
                Utterance.SetVolume(active, Math.Clamp(settings.Volume / 100f, 0, 1));
                float rate = *(float*)Symbol("AVSpeechUtteranceDefaultSpeechRate") * MathF.Pow(2, settings.Rate / 10f);
                Utterance.SetRate(active, Math.Clamp(rate, *(float*)Symbol("AVSpeechUtteranceMinimumSpeechRate"),
                    *(float*)Symbol("AVSpeechUtteranceMaximumSpeechRate")));
                request = requestId;
                Synth.SpeakUtterance(synth, active);
            }
            catch (Exception) { StopOnHost(); Unavailable(); }
        }
        protected override void StopOnHost()
        {
            nint current = active;
            active = 0; request = 0;
            if (current == 0) return;
            try { Synth.StopSpeakingAtBoundary(synth, 0); }
            finally { NSObject.Release(current); }
        }
        protected override void DisposeOnHost()
        {
            sessions.Remove(synth);
            Synth.SetDelegate(synth, 0);
            try { StopOnHost(); }
            finally { NSObject.Release(synth); synth = 0; }
        }
    }
}
