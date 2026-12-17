using System.Runtime.InteropServices;
using WindEngine.Input;
using static Vita.SceImeEvent;

namespace WindEngine.Platforms.Vita.Homebrew;

// sceImeUpdate delivers events synchronously. Never call UI code from a native callback.
internal sealed unsafe class VitaInlineKeyboard : IDisposable
{
    private const int Capacity = SCE_IME_MAX_TEXT_LENGTH + SCE_IME_MAX_PREEDIT_LENGTH + 1;
    private const SceSysmoduleModuleId Module = SceSysmoduleModuleId.SCE_SYSMODULE_IME;
    private struct Session
    {
        public fixed byte Work[SCE_IME_WORK_BUFFER_SIZE];
        public fixed ushort Initial[SCE_IME_MAX_TEXT_LENGTH + 1];
        public fixed ushort Output[Capacity];
        public fixed char Snapshot[Capacity];
        public uint Length, Start, Count, Caret, Height;
        public bool Edited, Moved, Close, Enter, Invalid;
    }

    private Session* data;
    private bool loaded, open;
    private string committed;
    private int caret = -1;
    private TextInputRectangle rectangle;
    private int limit;
    private bool multiline;
    internal int Height => data == null ? 0 : (int)data->Height;
    internal bool Closed => data->Close;
    internal bool Enter => data->Enter;
    internal bool Composing => data->Count != 0;

    internal static VitaInlineKeyboard TryOpen(TextInputState state)
    {
        if (state.IsSecure || state.SelectionStart != state.SelectionEnd) return null;
        var keyboard = new VitaInlineKeyboard();
        try
        {
            if (keyboard.Start(state)) return keyboard;
        }
        catch
        {
            keyboard.Dispose();
            throw;
        }
        keyboard.Dispose();
        return null;
    }

    private bool Start(TextInputState state)
    {
        limit = Math.Min(SCE_IME_MAX_TEXT_LENGTH, state.MaxLength);
        if (limit <= 0 || state.Text.Length > limit || state.Text.Contains('\0')) return false;
        if (sceSysmoduleIsLoaded(Module) != 0)
        {
            if (sceSysmoduleLoadModule(Module) < 0) return false;
            loaded = true;
        }
        data = (Session*)NativeMemory.AllocZeroed((nuint)sizeof(Session));
        committed = state.Text;
        multiline = state.Multiline;
        committed.AsSpan().CopyTo(new Span<char>(data->Initial, limit));
        committed.AsSpan().CopyTo(new Span<char>(data->Snapshot, limit));
        data->Length = (uint)committed.Length;
        SceImeParam param;
        sceImeParamInit(&param);
        param.work = data->Work;
        param.arg = data;
        param.handler = &OnEvent;
        param.maxTextLength = (uint)limit;
        param.inputTextBuffer = data->Output;
        param.initialText = data->Initial;
        param.type = (uint)KeyboardType(state.Options.KeyboardType);
        param.enterLabel = (byte)EnterLabel(state.Options.ReturnKeyType);
        if (multiline) param.option |= (uint)SceImeOption.SCE_IME_OPTION_MULTILINE;
        if (state.Options.AutoCapitalize == false) param.option |= (uint)SceImeOption.SCE_IME_OPTION_NO_AUTO_CAPITALIZATION;
        if (state.Options.AutoCorrect == false || state.Options.Suggestions == false)
            param.option |= (uint)SceImeOption.SCE_IME_OPTION_NO_ASSISTANCE;
        int rc = sceImeOpen(&param);
        if (rc < 0) Console.Error.WriteLine($"sceImeOpen failed (0x{rc:x8})");
        open = rc >= 0;
        return open;
    }

    internal static SceImeType KeyboardType(TextKeyboardType type) => type switch
    {
        TextKeyboardType.Number => SceImeType.SCE_IME_TYPE_NUMBER,
        TextKeyboardType.Decimal or TextKeyboardType.Phone => SceImeType.SCE_IME_TYPE_EXTENDED_NUMBER,
        TextKeyboardType.Url => SceImeType.SCE_IME_TYPE_URL,
        TextKeyboardType.Email => SceImeType.SCE_IME_TYPE_MAIL,
        _ => SceImeType.SCE_IME_TYPE_DEFAULT
    };

    internal static SceImeEnterLabel EnterLabel(TextReturnKeyType type) => type switch
    {
        TextReturnKeyType.Send => SceImeEnterLabel.SCE_IME_ENTER_LABEL_SEND,
        TextReturnKeyType.Search => SceImeEnterLabel.SCE_IME_ENTER_LABEL_SEARCH,
        TextReturnKeyType.Go => SceImeEnterLabel.SCE_IME_ENTER_LABEL_GO,
        _ => SceImeEnterLabel.SCE_IME_ENTER_LABEL_DEFAULT
    };

    [UnmanagedCallersOnly]
    private static void OnEvent(void* arg, SceImeEventData* ev)
    {
        Session* s = (Session*)arg;
        switch ((SceImeEvent)ev->id)
        {
            case SCE_IME_EVENT_OPEN:
            case SCE_IME_EVENT_CHANGE_SIZE:
                s->Height = Math.Min(ev->param.rect.height, 544u);
                break;
            case SCE_IME_EVENT_UPDATE_TEXT:
                var text = ev->param.text;
                if (text.str == null) { s->Invalid = true; break; }
                int i = 0;
                for (; i < Capacity && text.str[i] != 0; i++) s->Snapshot[i] = (char)text.str[i];
                if (i == Capacity || text.preeditLength > i || (text.preeditLength > 0 && text.preeditIndex > i - text.preeditLength))
                { s->Invalid = true; break; }
                s->Length = (uint)i;
                s->Start = text.preeditLength == 0 ? 0 : text.preeditIndex;
                s->Count = text.preeditLength;
                s->Caret = text.caretIndex;
                s->Edited = true;
                break;
            case SCE_IME_EVENT_UPDATE_CARET:
                s->Caret = ev->param.caretIndex;
                s->Moved = true;
                break;
            case SCE_IME_EVENT_PRESS_ENTER:
                s->Enter = true;
                s->Close = true;
                break;
            case SCE_IME_EVENT_PRESS_CLOSE:
                s->Close = true;
                break;
        }
    }

    internal bool Update(TextInputState state, out TextInputEdit edit, out TextCompositionEventArgs composition)
    {
        edit = null;
        composition = null;
        // A programmatic replacement or a rejected edit invalidates the native snapshot.
        if (state.IsSecure || state.Multiline != multiline || Math.Min(state.MaxLength, SCE_IME_MAX_TEXT_LENGTH) != limit ||
            state.Text != committed || state.SelectionAnchor != state.SelectionCaret) return false;
        var rect = state.CaretRectangle;
        if (!Composing && (caret != state.SelectionCaret || rectangle != rect))
        {
            rectangle = rect;
            caret = state.SelectionCaret;
            SceImeCaret target = new()
            {
                index = (uint)caret, x = (uint)Math.Clamp(rect.X, 0, 959), y = (uint)Math.Clamp(rect.Y, 0, 543),
                height = (uint)Math.Clamp(rect.Height, 1, 544)
            };
            if (sceImeSetCaret(&target) < 0) return false;
        }
        if (sceImeUpdate() < 0 || data->Invalid) return false;
        if (!data->Edited && !data->Moved) return true;
        data->Edited = data->Moved = false;
        string full = new(data->Snapshot, 0, (int)data->Length);
        var parts = Split(full, (int)data->Start, (int)data->Count, (int)Math.Min(data->Caret, (uint)full.Length));
        if (parts.Text.Length > limit) return false;
        committed = parts.Text;
        caret = parts.Caret;
        if (state.Text != committed) edit = TextInputEdit.ReplaceRange(0, state.Text.Length, committed, caret, caret);
        else if (state.SelectionCaret != caret) edit = TextInputEdit.SetSelection(caret, caret);
        composition = new(parts.Preedit, parts.Offset, 0);
        return true;
    }

    internal static (string Text, int Caret, string Preedit, int Offset) Split(string value, int start, int count, int cursor)
    {
        if (count == 0) return (value, TextInputState.NormalizeUtf16Index(value, cursor), "", 0);
        return (value.Remove(start, count), start, value.Substring(start, count), Math.Clamp(cursor - start, 0, count));
    }

    public void Dispose()
    {
        if (open) sceImeClose();
        open = false;
        NativeMemory.Free(data);
        data = null;
        if (loaded) sceSysmoduleUnloadModule(Module);
        loaded = false;
    }
}
