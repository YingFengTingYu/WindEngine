namespace WindEngine.UI;

public partial class UiTextInputNode
{
    internal enum EditCommand { SelectAll, Cut, Copy, Paste }
    private (Task<string> Read, EditState Selection, IAsyncClipboardReader Clipboard)? pendingPaste;

    internal bool CanEdit(EditCommand command)
    {
        if (!IsFocused || IsComposing) return false;
        return command switch
        {
            EditCommand.SelectAll => Text.Length != 0,
            EditCommand.Copy or EditCommand.Cut => PasswordChar == '\0' && HasSelection && Services?.TextInput is IClipboardHandler,
            EditCommand.Paste => Services?.TextInput is IClipboardHandler,
            _ => false
        };
    }

    internal bool ExecuteEditCommand(EditCommand command)
    {
        if (!CanEdit(command)) return command == EditCommand.SelectAll;
        switch (command)
        {
            case EditCommand.SelectAll:
                SetSelection(0, Text.Length);
                break;
            case EditCommand.Copy:
                ((IClipboardHandler)Services.TextInput).SetClipboardText(GetSelectedText());
                break;
            case EditCommand.Cut:
                CutSelection((IClipboardHandler)Services.TextInput);
                break;
            case EditCommand.Paste when Services.TextInput is IAsyncClipboardReader reader:
                pendingPaste = (ReadClipboard(reader), new EditState(Text, anchor, caret), reader);
                CompletePendingPaste();
                break;
            case EditCommand.Paste:
                string value = ((IClipboardHandler)Services.TextInput).GetClipboardText();
                if (!string.IsNullOrEmpty(value)) InsertText(value);
                break;
        }
        return true;
    }

    private static async Task<string> ReadClipboard(IAsyncClipboardReader clipboard)
    {
        try { return await clipboard.TryGetClipboardTextAsync().ConfigureAwait(false); }
        catch (Exception) { return null; }
    }

    internal void CompletePendingPaste()
    {
        if (pendingPaste is not { } paste || !paste.Read.IsCompletedSuccessfully) return;
        pendingPaste = null;
        if (!string.IsNullOrEmpty(paste.Read.Result) && IsFocused && !IsComposing &&
            ReferenceEquals(activeTextInput, paste.Clipboard) && ReferenceEquals(Text, paste.Selection.Text) &&
            anchor == paste.Selection.Anchor && caret == paste.Selection.Caret)
            InsertText(paste.Read.Result);
    }

    internal bool PrepareEditMenu(UiPoint? point, bool touch)
    {
        if (!IsFocused || IsComposing || Font == null) return false;
        if (point is not { } position) return true;
        var hit = GetPointerCaret(ClampDragHit(AbsoluteToLocal(position)), preferContainingCell: touch);
        if (touch && Text.Length != 0)
        {
            var (start, end) = WordAt(hit);
            SetSelection(start, end);
        }
        else if (!HasSelection)
            SetSelection(hit, hit);
        return true;
    }

    internal bool HasEditSelection => HasSelection;

    internal UiRect GetEditCaretBounds(bool first)
    {
        var endpoint = first ? anchor : caret;
        if (Font == null) return GetAbsoluteBounds();
        UiRect inner = InnerRect;
        if (!Multiline)
        {
            GetSingleLineCaretRect(inner);
            var map = singleLine.Get(Font, GetDisplayText()).HitMap;
            float x = inner.X + map.CaretX(new TextCaret(DisplayOffset(endpoint.Offset), endpoint.Affinity)) - textOffsetX;
            return LocalToAbsolute(new UiRect(Math.Clamp(x, inner.Left, inner.Right), inner.Top, 1, inner.Height));
        }
        var layout = GetMultilineLayout();
        GetMultilineCaret(layout);
        var display = new TextCaret(DisplayOffset(endpoint.Offset), endpoint.Affinity);
        var pos = layout.GetCaretPosition(display);
        float left = Math.Clamp(inner.X + pos.X - RowOffset(layout, layout.GetLineIndex(display)), inner.Left, inner.Right);
        float top = inner.Y + pos.Y - scrollY;
        if (top + LineHeight < inner.Top || top >= inner.Bottom) return UiRect.Empty;
        return LocalToAbsolute(new UiRect(left, Math.Max(inner.Top, top), 1,
            Math.Min(inner.Bottom, top + LineHeight) - Math.Max(inner.Top, top)));
    }

    internal void DragEditHandle(bool first, UiPoint point)
    {
        if (!IsFocused || IsComposing) return;
        var hit = GetPointerCaret(ClampDragHit(AbsoluteToLocal(point)));
        if (first) SetSelection(hit, caret);
        else SetSelection(anchor, hit);
    }
}
