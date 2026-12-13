using Tizen.NUI;

namespace WindEngine.Platforms.Tizen;

/// <summary>Uses the TV's default NUI voice; does not claim voice enumeration or a screen-reader tree.</summary>
internal sealed class TizenSpeech : IAccessibilityOutput
{
    private readonly SynchronizationContext ui;
    private TTSPlayer player;
    private volatile AccessibilityOutputState state = AccessibilityOutputState.Starting;
    private int generation;
    private int pending;
    private volatile bool disposed;

    public static SpeechPlatform Create(SynchronizationContext ui) => new(
        () => global::Tizen.System.Information.TryGetValue("http://tizen.org/feature/speech.synthesis", out bool supported) && supported,
        _ => Task.FromResult<IReadOnlyList<AccessibilityVoice>>([]),
        () => new TizenSpeech(ui));

    private TizenSpeech(SynchronizationContext ui)
    {
        this.ui = ui;
        ui.Post(_ =>
        {
            if (disposed) return;
            Try(() =>
            {
                player = TTSPlayer.Get(TTSPlayer.TTSMode.Default);
                state = player == null ? AccessibilityOutputState.Unavailable : AccessibilityOutputState.Ready;
            });
        }, null);
    }

    public AccessibilityOutputState State => state;
    public void Configure(AccessibilitySpeechSettings settings) { }

    public void Speak(string text, bool interrupt)
    {
        if (disposed || string.IsNullOrWhiteSpace(text)) return;
        int tag = interrupt ? Interlocked.Increment(ref generation) : Volatile.Read(ref generation);
        if (Interlocked.Increment(ref pending) > 16)
        {
            Interlocked.Decrement(ref pending);
            if (interrupt) Stop();
            return;
        }
        ui.Post(_ =>
        {
            Interlocked.Decrement(ref pending);
            if (disposed || tag != Volatile.Read(ref generation) || player == null) return;
            Try(() => { if (interrupt) player.Stop(); player.Play(text); });
        }, null);
    }

    public void Stop()
    {
        Interlocked.Increment(ref generation);
        ui.Post(_ => Try(() => player?.Stop()), null);
    }

    public void Dispose()
    {
        disposed = true;
        state = AccessibilityOutputState.Unavailable;
        ui.Post(_ =>
        {
            Try(() => player?.Stop());
            player = null;
        }, null);
    }

    private void Try(Action operation)
    {
        try { operation(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        { state = AccessibilityOutputState.Unavailable; global::Tizen.Log.Warn("WindEngine", e.Message); }
    }
}
