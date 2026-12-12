using WindEngine.App;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WindEngine.Platforms.OpenHarmony;

// The XComponent session owns this adapter. Calls and completion callbacks run on its AppLoop thread.
internal sealed class HarmonySpeech(Action<string, JsonObject> send)
{
    private AccessibilityVoice[] voices = [];
    private readonly TaskCompletionSource<IReadOnlyList<AccessibilityVoice>> firstCatalog =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Output current;
    private int sequence;
    public SpeechPlatform Platform => new(() => voices.Length != 0,
        _ => firstCatalog.Task.IsCompleted ? Task.FromResult<IReadOnlyList<AccessibilityVoice>>(voices) : firstCatalog.Task, () => current = new Output(this, ++sequence));

    public void SetVoices(string json)
    {
        using var document = JsonDocument.Parse(json);
        var list = new List<AccessibilityVoice>();
        foreach (var voice in document.RootElement.EnumerateArray())
            list.Add(new(voice.GetProperty("id").GetString(), voice.GetProperty("name").GetString(), voice.GetProperty("language").GetString()));
        voices = list.ToArray();
        firstCatalog.TrySetResult(voices);
    }

    public void CloseCatalog() => firstCatalog.TrySetResult(Array.Empty<AccessibilityVoice>());

    public void Complete(int owner, string request, bool success)
    {
        if (current?.Id == owner) current.Complete(request, success);
    }

    private sealed class Output(HarmonySpeech service, int id) : IAccessibilityOutput
    {
        private readonly Queue<string> pending = new(16);
        private AccessibilitySpeechSettings settings;
        private bool closed, failed;
        private long sequence;
        private string active;
        public int Id => id;
        public AccessibilityOutputState State => closed || failed || service.voices.Length == 0 ? AccessibilityOutputState.Unavailable : AccessibilityOutputState.Ready;
        public void Configure(AccessibilitySpeechSettings value)
        {
            if (value.VoiceId != settings.VoiceId) Stop();
            settings = value;
        }
        public void Speak(string text, bool interrupt)
        {
            if (State != AccessibilityOutputState.Ready) return;
            if (interrupt) pending.Clear();
            else if (active != null)
            {
                if (pending.Count < 16) pending.Enqueue(text);
                return;
            }
            active = (++sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
            service.Send(id, 1, active, text, settings);
        }
        internal void Complete(string request, bool success)
        {
            if (closed || active != request) return;
            active = null;
            failed = !success;
            if (success && pending.TryDequeue(out var next)) Speak(next, false);
            if (failed) pending.Clear();
        }
        public void Stop()
        {
            pending.Clear();
            active = null;
            if (!closed) service.Send(id, 2, "", "", default);
        }
        public void Dispose()
        {
            if (closed) return;
            closed = true;
            pending.Clear();
            service.Send(id, 3, "", "", default);
            if (service.current == this) service.current = null;
        }
    }

    private void Send(int owner, int command, string request, string text, AccessibilitySpeechSettings settings) =>
        send("speech", new JsonObject { ["owner"] = owner, ["command"] = command, ["request"] = request, ["text"] = text,
            ["language"] = settings.Language ?? "", ["voiceId"] = settings.VoiceId ?? "", ["volume"] = settings.Volume, ["rate"] = settings.Rate });
}
