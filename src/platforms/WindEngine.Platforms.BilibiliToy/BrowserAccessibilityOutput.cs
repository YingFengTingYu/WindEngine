using System.Text.Json;

namespace WindEngine.Platforms.BilibiliToy
{
    internal sealed class BrowserAccessibilityOutput(IBrowserBridge bridge) : IAccessibilityOutput
    {
        internal static SpeechPlatform Platform(IBrowserBridge bridge) => new(bridge.IsSpeechSupported, _ =>
        {
            using var json = JsonDocument.Parse(bridge.GetSpeechVoicesJson());
            var voices = new List<AccessibilityVoice>();
            foreach (var item in json.RootElement.EnumerateArray())
                voices.Add(new(item.GetProperty("id").GetString(), item.GetProperty("name").GetString(), item.GetProperty("language").GetString()));
            return Task.FromResult<IReadOnlyList<AccessibilityVoice>>(voices);
        }, () => new BrowserAccessibilityOutput(bridge));

        private AccessibilitySpeechSettings settings = new("", 80, 0);
        private bool closed;
        public AccessibilityOutputState State => closed ? AccessibilityOutputState.Unavailable
            : (AccessibilityOutputState)bridge.GetSpeechState();

        public void Configure(AccessibilitySpeechSettings value)
        {
            if (settings.VoiceId != value.VoiceId) { Stop(); }
            settings = value;
        }

        public void Speak(string text, bool interrupt)
        {
            if (!closed) { bridge.SpeakText(text, settings.Language, settings.VoiceId, settings.Volume, settings.Rate, interrupt); }
        }

        public void Stop() { if (!closed) { bridge.StopSpeech(); } }
        public void Dispose() { Stop(); closed = true; }
    }
}