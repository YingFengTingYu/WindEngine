namespace WindEngine
{
    /// <summary>Host speech services. Query installed voices before enabling narration on platforms with asynchronous discovery.</summary>
    public sealed record SpeechPlatform(Func<bool> IsAvailable, Func<string, Task<IReadOnlyList<AccessibilityVoice>>> GetVoicesAsync, Func<IAccessibilityOutput> Open)
    {
        public static SpeechPlatform Unavailable { get; } = new(static () => false,
            static _ => Task.FromResult<IReadOnlyList<AccessibilityVoice>>(Array.Empty<AccessibilityVoice>()),
            static () => UnsupportedAccessibilityOutput.Instance);
    }
}
