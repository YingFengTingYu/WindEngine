namespace WindEngine.Platforms.Android.Input;

internal interface IAndroidImeSink
{
    void Commit(string text, int anchor, int caret);
    void Compose(string text, int selectionStart, int selectionLength, (int Start, int End)? replacementRange);
    void ReportSelection(int anchor, int caret, int composingStart, int composingEnd);
}

// Android delivers nested batches and may echo our last reported selection.
internal sealed class AndroidImeBatch(IAndroidImeSink sink, string text, int anchor, int caret)
{
    private (string Text, int Anchor, int Caret) committed = (text, anchor, caret);
    private (string Text, int Anchor, int Caret) sentCommit = (text, anchor, caret);
    private (string Text, int Start, int Length, (int Start, int End)? Range) composition = (string.Empty, 0, 0, null);
    private (string Text, int Start, int Length, (int Start, int End)? Range) sentComposition = (string.Empty, 0, 0, null);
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
        composition = (string.Empty, 0, 0, null);
    }

    public void SetComposition(string editable, int composingStart, int composingEnd, int start, int length)
    {
        // The Editable already contains the preedit. Map its span back to the
        // committed text by keeping the prefix and suffix outside it unchanged.
        // In particular, a shorter or longer suggestion must not move the end
        // of the committed replacement range.
        string value = editable[composingStart..composingEnd];
        int oldEnd = committed.Text.Length - (editable.Length - composingEnd);
        (int Start, int End)? range = oldEnd >= composingStart &&
            editable.AsSpan(0, composingStart).SequenceEqual(committed.Text.AsSpan(0, composingStart)) &&
            editable.AsSpan(composingEnd).SequenceEqual(committed.Text.AsSpan(oldEnd))
                ? (composingStart, oldEnd) : null;
        composition = value.Length == 0 ? (string.Empty, 0, 0, null) : (value, start, length, range);
    }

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
                sentComposition = (string.Empty, 0, 0, null);
                sink.Compose(string.Empty, 0, 0, null);
            }
            sink.Commit(committed.Text, committed.Anchor, committed.Caret);
        }

        if (sentComposition != composition)
        {
            sentComposition = composition;
            sink.Compose(composition.Text, composition.Start, composition.Length, composition.Range);
        }

        if (sentSelection != selection)
        {
            sentSelection = selection;
            sink.ReportSelection(selection.Anchor, selection.Caret, selection.Start, selection.End);
        }
    }
}

// The original down decides who owns the whole key pair, including repeats.
internal struct AndroidImeEnter
{
    private bool consumed;

    public bool Down(bool repeat, bool hasComposition)
    {
        if (!repeat) consumed = hasComposition;
        return consumed;
    }

    public bool Up()
    {
        bool result = consumed;
        consumed = false;
        return result;
    }
}
