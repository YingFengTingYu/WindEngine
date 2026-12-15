namespace WindEngine.UI.TextEditing;

internal sealed class TextEditHistory
{
    private const int Limit = 100;
    private readonly List<TextSnapshot> undo = [], redo = [];

    private long lastTyped;
    internal bool CanUndo => undo.Count > 0;
    internal bool CanRedo => redo.Count > 0;
    internal void BreakTyping() => lastTyped = 0;

    internal void Clear()
    {
        BreakTyping();
        undo.Clear();
        redo.Clear();
    }

    internal void Record(TextSnapshot snapshot, bool typing)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        bool merge = typing && lastTyped != 0 && now - lastTyped < System.Diagnostics.Stopwatch.Frequency;
        lastTyped = typing ? now : 0;
        if (merge) return;
        if (undo.Count == Limit) undo.RemoveAt(0);
        undo.Add(snapshot);
        redo.Clear();
    }

    internal bool Undo(TextSnapshot current, out TextSnapshot saved) => Transfer(undo, redo, current, out saved);
    internal bool Redo(TextSnapshot current, out TextSnapshot saved) => Transfer(redo, undo, current, out saved);

    private static bool Transfer(List<TextSnapshot> source, List<TextSnapshot> destination,
        TextSnapshot current, out TextSnapshot saved)
    {
        if (source.Count == 0)
        {
            saved = default;
            return false;
        }
        saved = source[^1];
        source.RemoveAt(source.Count - 1);
        destination.Add(current);
        return true;
    }
}
