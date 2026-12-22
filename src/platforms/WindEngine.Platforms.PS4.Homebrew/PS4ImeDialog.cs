using WindEngine.Input;
using static OpenOrbis.ImeDialog;
using static OpenOrbis.ShadPS4.ImeDialog;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>One outstanding native editor. The system owns access to the UTF-16 buffer until Term.</summary>
internal sealed unsafe class PS4ImeDialog : IDisposable
{
    private const uint Running = 1, Finished = 2;
    private const int Capacity = 2048;
    private readonly char[] buffer;
    private readonly string initial;
    private readonly bool multiline;
    private bool closed;

    internal PS4ImeDialog(int user, TextInputState state)
    {
        // shadPS4 can log the submitted value. Never pass the contents of a secure field.
        if (state.IsSecure)
            throw new NotSupportedException("PS4 secure fields require a physical keyboard.");
        int limit = Math.Min(state.MaxLength, Capacity);
        initial = state.Text;
        multiline = state.Multiline;
        if (limit < 1 || initial.Length > limit || initial.Contains('\0'))
            throw new NotSupportedException("PS4 IME requires a nonzero limit and at most 2048 UTF-16 units without NUL.");
        buffer = GC.AllocateArray<char>(limit + 1, pinned: true);
        initial.CopyTo(buffer);
        fixed (char* text = buffer)
        {
            OrbisImeDialogSetting settings = new()
            {
                userId = checked((uint)user),
                type = state.Options.KeyboardType switch
                {
                    TextKeyboardType.Email => OrbisImeType.ORBIS_TYPE_MAIL,
                    TextKeyboardType.Url => OrbisImeType.ORBIS_TYPE_TYPE_URL,
                    TextKeyboardType.Number => OrbisImeType.ORBIS_TYPE_NUMBER,
                    _ => OrbisImeType.ORBIS_TYPE_DEFAULT
                },
                enterLabel = state.Options.ReturnKeyType switch
                {
                    TextReturnKeyType.Go => OrbisButtonLabel.ORBIS_BUTTON_LABEL_GO,
                    TextReturnKeyType.Send => OrbisButtonLabel.ORBIS_BUTTON_LABEL_SEND,
                    TextReturnKeyType.Search => OrbisButtonLabel.ORBIS_BUTTON_LABEL_SEARCH,
                    _ => OrbisButtonLabel.ORBIS_BUTTON_LABEL_DEFAULT
                },
                option = state.Multiline ? 1u : 0u, // OrbisImeOption::MULTILINE
                maxTextLength = (uint)limit,
                inputTextBuffer = (ushort*)text,
                posx = 960, posy = 540,
                horizontalAlignment = OrbisHAlignment.ORBIS_H_CENTER,
                verticalAlignment = OrbisVAlignment.ORBIS_V_CENTER
            };
            Check(sceImeDialogInit(&settings, null), nameof(sceImeDialogInit));
        }
    }

    internal bool Poll(TextInputState current, out TextInputEdit edit)
    {
        edit = null;
        if (current.IsSecure || current.Text != initial || current.Multiline != multiline || current.MaxLength < 1)
        {
            Dispose();
            return true;
        }
        uint status = sceImeDialogGetStatus();
        if (status == Running) return false;
        if (status != Finished) throw new IOException($"Unexpected PS4 IME status {status}.");
        OrbisDialogResult result = default;
        try
        {
            Check(sceImeDialogGetResult(&result), nameof(sceImeDialogGetResult));
            if (result.endstatus == OrbisDialogResultStatus.ORBIS_DIALOG_OK)
            {
                int end = Array.IndexOf(buffer, '\0');
                if (end < 0) throw new InvalidDataException("Unterminated PS4 IME text.");
                string resultText = TextInputState.TruncateUtf16(new string(buffer, 0, end), current.MaxLength);
                if (resultText != initial && (end == 0 || resultText.Length != 0))
                    edit = TextInputEdit.ReplaceRange(0, initial.Length, resultText, resultText.Length, resultText.Length);
            }
            else if (result.endstatus is not (OrbisDialogResultStatus.ORBIS_DIALOG_CANCEL or OrbisDialogResultStatus.ORBIS_DIALOG_ABORD))
                throw new InvalidDataException($"Unknown PS4 IME result {result.endstatus}.");
        }
        finally { Dispose(); }
        return true;
    }

    public void Dispose()
    {
        if (closed) return;
        if (sceImeDialogGetStatus() == Running)
            Check(sceImeDialogAbort(), nameof(sceImeDialogAbort));
        Check(sceImeDialogTerm(), nameof(sceImeDialogTerm));
        Array.Clear(buffer);
        closed = true;
    }

    private static void Check(int status, string operation)
    {
        if (status < 0) throw new IOException($"{operation} failed (0x{status:x8}).");
    }
}
