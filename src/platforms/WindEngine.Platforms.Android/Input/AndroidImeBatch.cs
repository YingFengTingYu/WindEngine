namespace WindEngine.Platforms.Android;

internal interface IAndroidImeSink
{
    void Commit(string text, int anchor, int caret);
    void Compose(string text, int selectionStart, int selectionLength);
    void ReportSelection(int anchor, int caret, int composingStart, int composingEnd);
}

// Android delivers nested batches and may echo our last reported selection.
internal sealed class AndroidImeBatch(IAndroidImeSink sink, string text, int anchor, int caret)
{
    private (string Text, int Anchor, int Caret) committed = (text, anchor, caret);
    private (string Text, int Anchor, int Caret) sentCommit = (text, anchor, caret);
    private (string Text, int Start, int Length) composition = (string.Empty, 0, 0);
    private (string Text, int Start, int Length) sentComposition = (string.Empty, 0, 0);
    private (int Anchor, int Caret, int Start, int End) selection = (anchor, caret, -1, -1);
    private (int Anchor, int Caret, int Start, int End) sentSelection = (anchor, caret, -1, -1);
    private int nesting;
    private bool finishComposition;

    public void Begin() => nesting++;

    public bool End()
    {
        if (nesting > 0)
        {
            nesting--;
            Flush();
        }

        return nesting > 0;
    }

    public void SetCommitted(string value, int selectionAnchor, int selectionCaret)
    {
        committed = (value, selectionAnchor, selectionCaret);
        finishComposition |= sentComposition.Text.Length != 0;
        composition = (string.Empty, 0, 0);
    }

    public void SetComposition(string value, int start, int length) => composition = (value, start, length);

    public void UpdateSelection(int selectionAnchor, int selectionCaret, int composingStart, int composingEnd)
    {
        selection = (selectionAnchor, selectionCaret, composingStart, composingEnd);
        Flush();
    }

    private void Flush()
    {
        if (nesting > 0)
        {
            return;
        }

        if (finishComposition || sentCommit != committed)
        {
            finishComposition = false;
            sentCommit = committed;
            if (sentComposition.Text.Length != 0)
            {
                sentComposition = (string.Empty, 0, 0);
                sink.Compose(string.Empty, 0, 0);
            }
            sink.Commit(committed.Text, committed.Anchor, committed.Caret);
        }

        if (sentComposition != composition)
        {
            sentComposition = composition;
            sink.Compose(composition.Text, composition.Start, composition.Length);
        }

        if (sentSelection != selection)
        {
            sentSelection = selection;
            sink.ReportSelection(selection.Anchor, selection.Caret, selection.Start, selection.End);
        }
    }
}
