using System.Text;
using WindEngine.Input;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>US HID text and optional modal system editor. The engine owns the committed document.</summary>
internal sealed class PS4Keyboard(bool software = false, bool physical = true) : ITextInputEditHandler, ISoftwareKeyboardHandler
{
    private readonly HashSet<KeyCode> keys = new();
    private readonly StringBuilder pending = new();
    private int repeating;
    private long repeatAt;
    private KeyCode? edit;
    private bool caps, suppressed;
    private TextInputState session;
    private PS4ImeDialog dialog;
    private bool requested;
    internal bool Editing => dialog != null;
    internal bool CanRequest => software && Enabled && !Editing && !(physical && session.IsSecure);
    internal int UserId { get; set; } = -1;
    public bool Enabled => session != null;
    public int VirtualKeyboardHeight => 0;
    public event EventHandler<TextInputReceivedEventArgs> TextInput;
    public event EventHandler<TextInputEditEventArgs> TextEdit;
#pragma warning disable CS0067 // The modal editor only returns committed text.
    public event EventHandler<TextCompositionEventArgs> TextComposition;
#pragma warning restore CS0067
    internal InputKeyboardState State { get; private set; } = InputKeyboardState.Empty;

    public void StartTextInput(TextInputState state)
    {
        StopTextInput();
        session = state ?? throw new ArgumentNullException(nameof(state));
        requested = software && !physical;
    }

    bool ISoftwareKeyboardHandler.RequestOnTouchRelease => true;
    void ISoftwareKeyboardHandler.RequestSoftwareKeyboard(bool fromTouch) => requested = CanRequest;

    public void UpdateTextInputState(TextInputState state)
    {
        if (Enabled) session = state ?? throw new ArgumentNullException(nameof(state));
    }

    public void StopTextInput()
    {
        CancelDialog();
        Discard();
        session = null;
    }

    internal void CancelDialog()
    {
        dialog?.Dispose();
        dialog = null;
        requested = false;
    }

    internal void Discard()
    {
        pending.Clear();
        edit = null;
        repeating = 0;
    }

    internal void Suspend()
    {
        Discard();
        State = InputKeyboardState.Empty;
        suppressed = true;
    }

    internal void Update(ReadOnlySpan<ushort> scans, uint modifiers, long now)
    {
        if (suppressed)
        {
            suppressed = scans.Length > 0 || modifiers != 0;
            return;
        }
        // The pinned emulator reports modifiers in keycodes, leaving mods and locks zero.
        foreach (int scan in scans)
            if (scan is >= 224 and <= 231) modifiers |= 1u << (scan - 224);
        keys.Clear();
        for (int i = 0; i < 8; ++i)
            if ((modifiers & (1u << i)) != 0) keys.Add(Map(224 + i));
        bool shift = (modifiers & 0x22) != 0;
        bool shortcut = (modifiers & 0xdd) != 0;
        if (!scans.Contains((ushort)repeating)) repeating = 0;
        if (scans.Contains((ushort)57) && State.IsKeyUp(KeyCode.Capital)) caps = !caps;
        foreach (int scan in scans)
        {
            KeyCode key = Map(scan);
            if (key == KeyCode.Unknown || !keys.Add(key) || !State.IsKeyUp(key) || !Enabled || shortcut) continue;
            char value = Printable(scan, shift, caps);
            if (value != '\0') pending.Append(value);
            if (value != '\0' || IsEditing(key))
            {
                repeating = scan;
                repeatAt = now + 500;
            }
        }
        if (!keys.SetEquals(State.PressedKeys))
            State = keys.Count == 0 ? InputKeyboardState.Empty : new(keys);
        if (shortcut || !Enabled) repeating = 0;
        if (repeating != 0 && now >= repeatAt)
        {
            repeatAt = now + 50;
            char value = Printable(repeating, shift, caps);
            if (value != '\0') pending.Append(value);
            else edit = Map(repeating);
        }
    }

    internal void PumpText(Action<KeyCode> repeat)
    {
        if (Editing)
        {
            if (!dialog.Poll(session, out var replacement)) return;
            dialog = null;
            if (replacement != null && TextEdit is { } apply)
            {
                var owner = session;
                var args = new TextInputEditEventArgs(replacement);
                apply(this, args);
                if (session == owner) session = args.AcceptedState;
            }
            return;
        }
        if (requested && UserId >= 0)
        {
            requested = false;
            dialog = new(UserId, session);
            Suspend();
            return;
        }
        if (edit is { } key)
        {
            edit = null;
            repeat(key);
        }
        if (!Enabled || pending.Length == 0) return;
        string text = pending.ToString();
        pending.Clear();
        TextInput?.Invoke(this, new(text));
    }

    private static bool IsEditing(KeyCode key) => key is KeyCode.Back or KeyCode.Delete or
        KeyCode.Left or KeyCode.Right or KeyCode.Up or KeyCode.Down or KeyCode.Home or KeyCode.End;

    private static KeyCode Map(int code) => code switch
    {
        >= 4 and <= 29 => (KeyCode)('A' + code - 4),
        >= 30 and <= 39 => (KeyCode)"1234567890"[code - 30],
        40 or 88 => KeyCode.Return, 41 => KeyCode.Escape, 42 => KeyCode.Back,
        43 => KeyCode.Tab, 44 => KeyCode.Space,
        45 => (KeyCode)189, 46 or 103 => (KeyCode)187, 47 => (KeyCode)219, 48 => (KeyCode)221,
        49 => (KeyCode)220, 50 or 52 => (KeyCode)222, 51 => (KeyCode)186, 53 => (KeyCode)192,
        54 => (KeyCode)188, 55 => (KeyCode)190, 56 => (KeyCode)191, 57 => KeyCode.Capital,
        >= 58 and <= 69 => KeyCode.F1 + (code - 58),
        70 => KeyCode.Snapshot, 71 => KeyCode.Scroll, 72 => KeyCode.Pause,
        73 => KeyCode.Insert, 74 => KeyCode.Home, 75 => KeyCode.Prior,
        76 => KeyCode.Delete, 77 => KeyCode.End, 78 => KeyCode.Next,
        79 => KeyCode.Right, 80 => KeyCode.Left, 81 => KeyCode.Down, 82 => KeyCode.Up,
        83 => KeyCode.Numlock, 84 => KeyCode.Divide, 85 => KeyCode.Multiply,
        86 => KeyCode.Subtract, 87 => KeyCode.Add,
        >= 89 and <= 97 => KeyCode.Numpad1 + (code - 89), 98 => KeyCode.Numpad0,
        99 => KeyCode.Decimal, 100 => (KeyCode)226, 101 => KeyCode.Apps,
        >= 104 and <= 115 => KeyCode.F13 + (code - 104),
        224 or 228 => KeyCode.Control, 225 => KeyCode.LShift, 229 => KeyCode.RShift,
        226 or 230 => KeyCode.Menu, 227 => KeyCode.Lwin, 231 => KeyCode.Rwin,
        _ => KeyCode.Unknown
    };

    private static char Printable(int scan, bool shift, bool caps) => scan switch
    {
        >= 4 and <= 29 => (char)((shift ^ caps ? 'A' : 'a') + scan - 4),
        >= 30 and <= 39 => (shift ? "!@#$%^&*()" : "1234567890")[scan - 30],
        >= 44 and <= 56 => (shift ? " _+{}|~:\"~<>?" : " -=[]\\#;'`,./")[scan - 44],
        >= 84 and <= 87 => "/*-+"[scan - 84],
        >= 89 and <= 99 => "1234567890."[scan - 89],
        100 => shift ? '|' : '\\', 103 => '=',
        _ => '\0'
    };
}
