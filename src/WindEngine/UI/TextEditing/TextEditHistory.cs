namespace WindEngine.UI.TextEditing;

internal sealed class TextEditHistory
{
    private const int Limit = 100;
    private readonly List<TextSnapshot> undo = [], redo = [];

    internal void Clear()
    {
        undo.Clear();
        redo.Clear();
    }

    internal void Record(TextSnapshot snapshot)
    {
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
