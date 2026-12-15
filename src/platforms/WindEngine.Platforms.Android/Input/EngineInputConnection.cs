using WindEngine.Input;
using WindEngine.UI.TextEditing;
using global::Android.Content.PM;
using global::Android.Content;
using global::Android.Content.Res;
using global::Android.OS;
using global::Android.Runtime;
using global::Android.Text;
using global::Android.Views;
using global::Android.Views.InputMethods;
using global::Android.Window;
using global::Android.Widget;
using Java.Lang;
using WindEngine;
using AndroidFormat = global::Android.Graphics.Format;
using Exception = System.Exception;
using Math = System.Math;

namespace WindEngine.Platforms.Android.Input
{
    internal sealed class EngineInputConnection : BaseInputConnection, IAndroidImeSink
    {
        private readonly EngineSurfaceView owner;
        private readonly SpannableStringBuilder editable = new();
        private readonly InputMethodManager inputMethodManager;
        private readonly long connectionId;
        private readonly long sessionId;
        private readonly AndroidImeBatch batch;
        private AndroidImeEnter enterKey;
        private AndroidImeEnter numpadEnterKey;
        private readonly bool multiline;
        private readonly bool secure;
        private readonly TextInputPolicy policy;
        public EngineInputConnection(EngineSurfaceView targetView, TextInputState context, long sessionId, long connectionId) : base(targetView, true)
        {
            owner = targetView;
            this.sessionId = sessionId;
            this.connectionId = connectionId;
            inputMethodManager = owner.Context?.GetSystemService(Context.InputMethodService) as InputMethodManager;
            batch = new AndroidImeBatch(this, context.Text, context.SelectionAnchor, context.SelectionCaret);
            editable.Append(context.Text);
            Selection.SetSelection(editable, context.SelectionAnchor, context.SelectionCaret);
            multiline = context.Multiline;
            secure = context.IsSecure;
            policy = new(multiline, int.MaxValue, context.Options.SingleLineBreakMode);
        }

        public override IEditable Editable => editable;

        public override bool BeginBatchEdit()
        {
            batch.Begin();
            return true;
        }

        public override bool EndBatchEdit() => batch.End();

        public override bool PerformContextMenuAction(int id)
        {
            if (id is not (global::Android.Resource.Id.Paste or global::Android.Resource.Id.PasteAsPlainText))
            {
                return base.PerformContextMenuAction(id);
            }

            string value = owner.GetImeClipboardText(sessionId, connectionId);
            if (!string.IsNullOrEmpty(value))
            {
                using Java.Lang.String paste = new(value);
                return CommitReplacement(paste, 1);
            }

            return true;
        }

        public override bool CommitText(ICharSequence text, int newCursorPosition)
        {
            if (!multiline && !HasComposition() && text?.ToString() is "\n" or "\r" or "\r\n")
                return PerformEditorAction(ImeAction.Done);
            return CommitReplacement(text, newCursorPosition);
        }

        private bool CommitReplacement(ICharSequence text, int newCursorPosition)
        {
            // A second paste can arrive in the same batch. Normalize each paste before
            // Android positions the cursor, without turning a rejected paste into deletion.
            if (!multiline && text != null)
            {
                string raw = text.ToString();
                string accepted = policy.Normalize(raw);
                if (accepted != raw)
                {
                    if (policy.BreakMode == SingleLineBreakMode.FirstLine)
                        owner.DispatchRejectedLineBreak(sessionId, connectionId);
                    if (accepted.Length == 0) return true;
                    using var normalized = new Java.Lang.String(accepted);
                    return CommitNative(normalized, newCursorPosition);
                }
            }
            return CommitNative(text, newCursorPosition);
        }

        private bool CommitNative(ICharSequence text, int newCursorPosition)
        {
            bool result = base.CommitText(text, newCursorPosition);
            QueueCommittedState();
            return result;
        }

        public override bool SetComposingText(ICharSequence text, int newCursorPosition)
        {
            bool result = base.SetComposingText(text, newCursorPosition);
            if (HasComposition())
            {
                QueueCompositionUpdate();
            }
            else
            {
                QueueCommittedState();
            }

            return result;
        }

        public override bool FinishComposingText()
        {
            bool result = base.FinishComposingText();
            QueueCommittedState();
            return result;
        }

        public override bool SetComposingRegion(int start, int end)
        {
            bool result = base.SetComposingRegion(NormalizeUtf16Index(start), NormalizeUtf16Index(end));
            QueueCompositionUpdate();
            return result;
        }

        public override bool SetSelection(int start, int end)
        {
            start = NormalizeUtf16Index(start);
            end = NormalizeUtf16Index(end);
            if (start == GetSelectionStart() && end == GetSelectionEnd())
            {
                return true;
            }

            bool result = base.SetSelection(start, end);
            if (HasComposition())
            {
                QueueCompositionUpdate();
            }
            else
            {
                QueueCommittedState();
            }

            return result;
        }

        public override bool DeleteSurroundingText(int beforeLength, int afterLength)
        {
            ExpandDeletionToUtf16Boundaries(ref beforeLength, ref afterLength);
            bool result = base.DeleteSurroundingText(beforeLength, afterLength);
            if (HasComposition())
            {
                QueueCompositionUpdate();
            }
            else
            {
                QueueCommittedState();
            }

            return result;
        }

        public override bool DeleteSurroundingTextInCodePoints(int beforeLength, int afterLength)
        {
            bool result = base.DeleteSurroundingTextInCodePoints(beforeLength, afterLength);
            if (HasComposition())
            {
                QueueCompositionUpdate();
            }
            else
            {
                QueueCommittedState();
            }

            return result;
        }

        public override bool CommitCompletion(CompletionInfo text)
        {
            if (text?.Text == null)
            {
                return false;
            }

            return CommitText(text.Text, 1);
        }

        public override bool ReplaceText(int start, int end, ICharSequence text, int newCursorPosition, TextAttribute textAttribute)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(34))
            {
                return false;
            }

            bool result = base.ReplaceText(NormalizeUtf16Index(start), NormalizeUtf16Index(end), text, newCursorPosition, textAttribute);
            QueueCommittedState();
            return result;
        }

        public override bool SendKeyEvent(KeyEvent e)
        {
            if (multiline && e.KeyCode is (Keycode.MoveHome or Keycode.MoveEnd))
                return e.Action == KeyEventActions.Up ? owner.OnKeyUp(e.KeyCode, e) : owner.OnKeyDown(e.KeyCode, e);
            if (e.KeyCode is Keycode.Enter or Keycode.NumpadEnter)
            {
                ref AndroidImeEnter key = ref (e.KeyCode == Keycode.Enter ? ref enterKey : ref numpadEnterKey);
                bool consumed = e.Action switch
                {
                    KeyEventActions.Down => key.Down(e.RepeatCount != 0, HasComposition()),
                    KeyEventActions.Up => key.Up(),
                    _ => false,
                };
                if (consumed)
                {
                    // The IME still owns this span. Finishing it here makes an
                    // IME's next setComposingText insert a second copy instead
                    // of replacing the preedit. Wait for its own finish/commit.
                    return true;
                }
            }

            bool handledByEditable = e.KeyCode is Keycode.Del or Keycode.ForwardDel or Keycode.DpadLeft or Keycode.DpadRight or Keycode.MoveHome or Keycode.MoveEnd;
            if (e.Action == KeyEventActions.Up && handledByEditable)
            {
                return true;
            }

            if (e.Action == KeyEventActions.Down)
            {
                switch (e.KeyCode)
                {
                    case Keycode.Del:
                        return DeleteFromKey(true);
                    case Keycode.ForwardDel:
                        return DeleteFromKey(false);
                    case Keycode.DpadLeft:
                        return MoveSelection(-1, e.IsShiftPressed);
                    case Keycode.DpadRight:
                        return MoveSelection(1, e.IsShiftPressed);
                    case Keycode.MoveHome:
                        return SetSelection(e.IsShiftPressed ? GetSelectionStart() : 0, 0);
                    case Keycode.MoveEnd:
                        return SetSelection(e.IsShiftPressed ? GetSelectionStart() : editable.Length(), editable.Length());
                }

                MetaKeyStates shortcutModifiers = MetaKeyStates.CtrlOn | MetaKeyStates.AltOn | MetaKeyStates.MetaOn;
                int codePoint = e.UnicodeChar;
                if ((e.MetaState & shortcutModifiers) == 0 && codePoint > 0 && codePoint <= 0x10ffff && codePoint is not (>= 0xd800 and <= 0xdfff) && (codePoint >= 0x10000 || !char.IsControl((char)codePoint)))
                {
                    using Java.Lang.String character = new(char.ConvertFromUtf32(codePoint));
                    return CommitText(character, 1);
                }
            }

            return e.Action == KeyEventActions.Up ? owner.OnKeyUp(e.KeyCode, e) : owner.OnKeyDown(e.KeyCode, e);
        }

        private bool DeleteFromKey(bool backward)
        {
            if (!HasComposition())
            {
                return DeleteSurroundingText(backward ? 1 : 0, backward ? 0 : 1);
            }

            // BaseInputConnection.DeleteSurroundingText 会跳过组合区，不能用它模拟组合区内的删除键。
            int compositionStart = GetComposingSpanStart(editable);
            int compositionEnd = GetComposingSpanEnd(editable);
            int start = Math.Clamp(Math.Min(GetSelectionStart(), GetSelectionEnd()), compositionStart, compositionEnd);
            int end = Math.Clamp(Math.Max(GetSelectionStart(), GetSelectionEnd()), compositionStart, compositionEnd);
            if (start == end)
            {
                if (backward)
                {
                    start = Math.Max(compositionStart, GetAdjacentCursor(start, -1));
                }
                else
                {
                    end = Math.Min(compositionEnd, GetAdjacentCursor(end, 1));
                }
            }

            editable.Delete(start, end);
            Selection.SetSelection(editable, start);
            if (GetComposingSpanStart(editable) == GetComposingSpanEnd(editable))
            {
                RemoveComposingSpans(editable);
            }

            if (HasComposition())
            {
                QueueCompositionUpdate();
            }
            else
            {
                QueueCommittedState();
            }

            return true;
        }

        private bool MoveSelection(int offset, bool extendSelection)
        {
            int selectionStart = GetSelectionStart();
            int selectionEnd = GetSelectionEnd();
            if (!extendSelection && selectionStart != selectionEnd)
            {
                int collapsed = offset < 0 ? Math.Min(selectionStart, selectionEnd) : Math.Max(selectionStart, selectionEnd);
                return SetSelection(collapsed, collapsed);
            }

            int anchor = extendSelection ? selectionStart : selectionEnd;
            int cursor = GetAdjacentCursor(selectionEnd, offset);
            return SetSelection(anchor, cursor);
        }

        private int GetAdjacentCursor(int cursor, int offset)
        {
            if (offset < 0 && cursor >= 2 && char.IsHighSurrogate(editable.CharAt(cursor - 2)) && char.IsLowSurrogate(editable.CharAt(cursor - 1)))
            {
                return cursor - 2;
            }

            if (offset > 0 && cursor + 1 < editable.Length() && char.IsHighSurrogate(editable.CharAt(cursor)) && char.IsLowSurrogate(editable.CharAt(cursor + 1)))
            {
                return cursor + 2;
            }

            return Math.Clamp(cursor + offset, 0, editable.Length());
        }

        private bool HasComposition()
        {
            return GetComposingSpanStart(editable) >= 0 && GetComposingSpanEnd(editable) >= 0;
        }

        private int GetSelectionStart()
        {
            return Math.Max(0, Selection.GetSelectionStart(editable));
        }

        private int GetSelectionEnd()
        {
            return Math.Max(0, Selection.GetSelectionEnd(editable));
        }

        private void ExpandDeletionToUtf16Boundaries(ref int beforeLength, ref int afterLength)
        {
            int selectionStart = Math.Min(GetSelectionStart(), GetSelectionEnd());
            int selectionEnd = Math.Max(GetSelectionStart(), GetSelectionEnd());
            beforeLength = Math.Max(0, beforeLength);
            afterLength = Math.Max(0, afterLength);
            int beforeStart = Math.Max(0, selectionStart - beforeLength);
            if (IsInsideSurrogatePair(beforeStart))
            {
                beforeLength++;
            }

            int afterEnd = Math.Min(editable.Length(), selectionEnd + afterLength);
            if (IsInsideSurrogatePair(afterEnd))
            {
                afterLength++;
            }
        }

        private int NormalizeUtf16Index(int index)
        {
            int normalizedIndex = Math.Clamp(index, 0, editable.Length());
            return IsInsideSurrogatePair(normalizedIndex) ? normalizedIndex - 1 : normalizedIndex;
        }

        private bool IsInsideSurrogatePair(int index)
        {
            return index > 0 && index < editable.Length() && char.IsHighSurrogate(editable.CharAt(index - 1)) && char.IsLowSurrogate(editable.CharAt(index));
        }

        private void QueueCommittedState()
        {
            int anchor = GetSelectionStart();
            int caret = GetSelectionEnd();
            batch.SetCommitted(editable.ToString(), anchor, caret);
            batch.UpdateSelection(anchor, caret, GetComposingSpanStart(editable), GetComposingSpanEnd(editable));
        }

        private void QueueCompositionUpdate()
        {
            int start = GetComposingSpanStart(editable);
            int end = GetComposingSpanEnd(editable);
            if (start < 0 || end < start)
            {
                QueueCommittedState();
                return;
            }

            int anchor = GetSelectionStart();
            int caret = GetSelectionEnd();
            int compositionLength = end - start;
            int selectionStart = Math.Clamp(Math.Min(anchor, caret) - start, 0, compositionLength);
            int selectionEnd = Math.Clamp(Math.Max(anchor, caret) - start, selectionStart, compositionLength);
            batch.SetComposition(editable.ToString(), start, end, selectionStart, selectionEnd - selectionStart);
            batch.UpdateSelection(anchor, caret, start, end);
        }

        void IAndroidImeSink.Commit(string text, int anchor, int caret)
        {
            owner.DispatchImeSessionReplacement(sessionId, connectionId, text, anchor, caret);
        }

        void IAndroidImeSink.Compose(string text, int start, int length, (int Start, int End)? replacementRange)
        {
            owner.DispatchImeSessionComposition(sessionId, connectionId, text, start, length, replacementRange);
        }

        void IAndroidImeSink.ReportSelection(int anchor, int caret, int composingStart, int composingEnd)
        {
            if (owner.IsCurrentInputConnection(sessionId, connectionId))
            {
                inputMethodManager?.UpdateSelection(owner, anchor, caret, composingStart, composingEnd);
            }
        }

        public override bool PerformEditorAction(ImeAction actionCode)
        {
            if (!HasComposition()) owner.DispatchImeAction(sessionId, connectionId);
            return true;
        }

        public override ICharSequence GetSelectedTextFormatted(GetTextFlags flags) =>
            secure ? null : base.GetSelectedTextFormatted(flags);

        public override ICharSequence GetTextBeforeCursorFormatted(int length, GetTextFlags flags) =>
            secure ? new Java.Lang.String("") : base.GetTextBeforeCursorFormatted(length, flags);

        public override ICharSequence GetTextAfterCursorFormatted(int length, GetTextFlags flags) =>
            secure ? new Java.Lang.String("") : base.GetTextAfterCursorFormatted(length, flags);

        public override SurroundingText GetSurroundingText(int beforeLength, int afterLength, int flags) =>
            secure || !OperatingSystem.IsAndroidVersionAtLeast(31) ? null : base.GetSurroundingText(beforeLength, afterLength, flags);
    }
}
