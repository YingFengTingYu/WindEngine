using WindEngine.Input;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.UI.Input;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Controls;

public partial class UiTextInputNode
{
    private int lastBackspaceCharUpdate = -1;
    private int lastBackspaceKeyUpdate = -1;
    private Utf16TextInput characterInput;
    private bool enterKeyHeld;

    protected internal override bool OnKeyDown(UiInputRouter inputRouter, KeyCode key)
    {
        // The IME owns navigation until it commits or cancels the preedit.
        if (IsComposing && key is KeyCode.Return or KeyCode.Up or KeyCode.Down or
            KeyCode.Left or KeyCode.Right or KeyCode.Home or KeyCode.End or KeyCode.Prior or KeyCode.Next or
            KeyCode.Back or KeyCode.Delete or KeyCode.Tab)
        {
            if (key == KeyCode.Return) enterKeyHeld = true;
            return true;
        }
        if (Multiline && HandleMultilineKey(key)) return true;
        bool control = IsControlDown();
        if (control)
        {
            if (key == (KeyCode)'Z') { if (IsShiftDown()) Redo(); else Undo(); return true; }
            if (key == (KeyCode)'Y') { Redo(); return true; }
            if (key == (KeyCode)'A') return ExecuteEditCommand(EditCommand.SelectAll);
            if (key == (KeyCode)'C') return ExecuteEditCommand(EditCommand.Copy);
            if (key == (KeyCode)'X') return ExecuteEditCommand(EditCommand.Cut);
            if (key == (KeyCode)'V') return ExecuteEditCommand(EditCommand.Paste);
        }

        switch (key)
        {
            case KeyCode.Left:
                MoveHorizontally(-1, control);
                return true;
            case KeyCode.Right:
                MoveHorizontally(1, control);
                return true;
            case KeyCode.Home:
            case KeyCode.End:
                var edge = key == KeyCode.Home ? new TextCaret(0) : new TextCaret(Text.Length, TextAffinity.Upstream);
                SetSelection(IsShiftDown() ? SelectionAnchor : edge, edge);
                return true;
            case KeyCode.Back:
                int keyUpdateCount = GetWidgetUpdateCount();
                if (keyUpdateCount >= 0 && this.lastBackspaceCharUpdate == keyUpdateCount)
                {
                    this.lastBackspaceCharUpdate = -1;
                    return true;
                }

                DeleteInDirection(-1, control);
                if (keyUpdateCount >= 0)
                {
                    this.lastBackspaceKeyUpdate = keyUpdateCount;
                }

                return true;
            case KeyCode.Delete:
                DeleteInDirection(1, control);
                return true;
            case KeyCode.Tab when AcceptsTab && !IsReadOnly && !IsShiftDown() && !control:
                InsertText("\t");
                return true;
            case KeyCode.Return:
                enterKeyHeld = true;
                HandleEnter();
                return true;
            case KeyCode.Space:
                return true;
            default:
                return false;
        }
    }

    protected internal override bool OnTextInput(UiInputRouter inputRouter, TextCharacter character)
    {
        if (IsReadOnly) return true;
        char value = character;
        if (char.IsSurrogate(value))
        {
            if (characterInput.Append(value) is { } text) InsertText(text, typing: true);
            return true;
        }

        characterInput.Reset();
        if (value == '\b')
        {
            int charUpdateCount = GetWidgetUpdateCount();
            if (charUpdateCount >= 0 && this.lastBackspaceKeyUpdate == charUpdateCount)
            {
                this.lastBackspaceKeyUpdate = -1;
                return true;
            }

            DeleteInDirection(-1, IsControlDown());
            if (charUpdateCount >= 0)
            {
                this.lastBackspaceCharUpdate = charUpdateCount;
            }

            return true;
        }

        if (TextLineBreaker.IsHardBreak(value))
        {
            if (!IsComposing && !enterKeyHeld)
            {
                if (value is '\r' or '\n') HandleEnter();
                else if (Multiline) InsertText(value.ToString());
            }
            return true;
        }

        if (value == '\u007f')
        {
            DeleteInDirection(1);
            return true;
        }

        if (value == '\t' || char.IsControl(value))
        {
            return false;
        }

        InsertText(value.ToString(), typing: true);
        return true;
    }

    protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
    {
        if (command == UiCommand.Activate)
        {
            Submit();
            return true;
        }

        return base.OnCommand(inputRouter, command);
    }

    private void HandleEnter()
    {
        if (IsReadOnly || IsComposing) return;
        if (Multiline && (!SubmitOnEnter || AcceptsShiftEnter && IsShiftDown())) InsertText("\n");
        else Submit();
    }

    private void Submit()
    {
        if (IsComposing || IsReadOnly) return;
        editor.BreakTyping();
        if (Validate()) Submitted?.Invoke(this, Text);
    }

    protected internal override bool OnKeyUp(UiInputRouter router, KeyCode key)
    {
        if (key == KeyCode.Return) enterKeyHeld = false;
        return base.OnKeyUp(router, key);
    }

    private void DeleteInDirection(int direction, bool byWord = false)
    {
        if (!IsReadOnly && !IsComposing) ApplyChange(editor.Delete(direction, byWord ? DictionaryBreaks : null));
    }

    private void MoveHorizontally(int direction, bool byWord)
    {
        bool extend = IsShiftDown();
        TextSelection next;
        if (byWord || Font == null || PrepareLayout().Display.MaskGraphemesJoin())
            next = editor.Move(direction, extend, byWord ? DictionaryBreaks : null);
        else
            next = VisualNavigation.Horizontal(view, editor.Selection, direction, extend);
        SetSelection(next.Anchor, next.Caret);
    }

    private bool HandleMultilineKey(KeyCode key)
    {
        if (key is not (KeyCode.Up or KeyCode.Down or KeyCode.Home or KeyCode.End or KeyCode.Prior or KeyCode.Next)) return false;
        var layout = PrepareLayout();
        var (next, column) = VisualNavigation.ByLine(layout, key, IsControlDown());
        SetSelection(IsShiftDown() ? SelectionAnchor : next, next);
        layout.PreferredColumn = column;
        return true;
    }

    private int GetWidgetUpdateCount()
    {
        return Services?.UpdateCount ?? -1;
    }

    private bool IsControlDown()
    {
        bool[] keyDown = Services?.KeyDown;
        return keyDown != null && keyDown[(int)KeyCode.Control];
    }

    private bool IsShiftDown()
    {
        bool[] keyDown = Services?.KeyDown;
        return keyDown != null && keyDown[(int)KeyCode.Shift];
    }
}
