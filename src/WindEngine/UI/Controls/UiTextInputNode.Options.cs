using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Input;
using WindEngine.Text;
using WindEngine.UI.Geometry;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Controls;

public enum TextRejection { LengthLimit, GraphemeLimit, LineBreak, Filter }

public partial class UiTextInputNode
{
    private bool readOnly, clearButton;
    private TextInputOptions options;
    private TextSelection publishedSelection;
    private TextAlignment alignment;
    private UiTextWrapping wrapping = UiTextWrapping.Wrap;
    private int minLines, maxLines;
    private Image prefixIcon, suffixIcon;
    private Color? selectionColor;
    private TimeSpan blinkInterval;
    private double nextBlink;
    private bool caretHidden;
    private Func<string, string?>? validator;
    private Color errorColor = new(230, 80, 80, 255);

    public event Action<UiTextInputNode>? SelectionChanged;
    public event Action<UiTextInputNode>? CaretChanged;
    public event Action<UiTextInputNode, TextRejection>? TextRejected;

    /// <summary>Allow navigation and copying without opening the keyboard. Text can still be set by the application.</summary>
    public bool IsReadOnly
    {
        get => readOnly;
        set
        {
            if (readOnly == value) return;
            readOnly = value;
            CancelPendingInput();
            EndPointerSelection();
            Session?.Refresh(this);
            NotifyAccessibilityChanged();
            LayoutChanged();
        }
    }

    public bool SelectAllOnFocus { get; set; }
    public bool AcceptsTab { get; set; }
    public bool DragSelectionEnabled { get; set; }

    /// <summary>Reveal only changes the display. The IME, history and clipboard keep their password restrictions.</summary>
    public bool RevealPassword
    {
        get => editor.RevealPassword;
        set
        {
            if (value == RevealPassword) return;
            editor.RevealPassword = value;
            LayoutChanged();
        }
    }

    /// <summary>Optional limit in extended grapheme clusters, independent of MaxLength (UTF-16).</summary>
    public int MaxGraphemes
    {
        get => editor.MaxGraphemes;
        set
        {
            value = Math.Max(0, value);
            if (value != MaxGraphemes) ApplyChange(editor.SetMaxGraphemes(value));
        }
    }

    public SingleLineBreakMode SingleLineBreakMode
    {
        get => editor.BreakMode;
        set
        {
            editor.BreakMode = value;
            SetOptions(options with { SingleLineBreakMode = value });
        }
    }

    internal void ReportRejectedLineBreak() => TextRejected?.Invoke(this, TextRejection.LineBreak);

    /// <summary>Accept or reject the entire proposed document after normalization. Never sees preedit.</summary>
    public Predicate<string>? InputFilter
    {
        get => editor.InputFilter;
        set
        {
            if (editor.InputFilter == value) return;
            editor.InputFilter = value;
            ClearUndoHistory();
        }
    }

    /// <summary>Return an error message for an invalid draft, or null. Invalid drafts remain editable.</summary>
    public Func<string, string?>? Validator
    {
        get => validator;
        set { validator = value; Validate(); }
    }

    public string? ValidationError { get; private set; }
    public bool HasError => !string.IsNullOrEmpty(ValidationError);
    public Color ErrorColor { get => errorColor; set { errorColor = value; InvalidateVisual(); } }

    public bool Validate()
    {
        string error = validator?.Invoke(Text);
        if (error != ValidationError)
        {
            ValidationError = error;
            InvalidateVisual();
        }
        return !HasError;
    }

    public int SelectionLength => editor.Selection.End - editor.Selection.Start;
    public string SelectedText
    {
        get => editor.Secure ? string.Empty : GetSelectedText();
        set
        {
            if (IsReadOnly || IsComposing) return;
            if (string.IsNullOrEmpty(value)) ApplyChange(editor.DeleteSelection());
            else InsertText(value);
        }
    }

    public bool CanUndo => !IsReadOnly && editor.CanUndo;
    public bool CanRedo => !IsReadOnly && editor.CanRedo;
    public bool CanCut => CanEdit(EditCommand.Cut);
    public bool CanCopy => CanEdit(EditCommand.Copy);
    public bool CanPaste => CanEdit(EditCommand.Paste);
    public bool Copy() => ExecuteEditCommand(EditCommand.Copy);
    public bool Cut() => ExecuteEditCommand(EditCommand.Cut);
    public bool Paste() => ExecuteEditCommand(EditCommand.Paste);
    public void ClearUndoHistory() => editor.ClearHistory();
    public void SelectAll() => SetSelection(0, Text.Length);
    public void Clear() => ReplaceAll(string.Empty);

    internal bool ReplaceAll(string value)
    {
        if (IsReadOnly || IsComposing) return false;
        value ??= string.Empty;
        editor.BreakTyping();
        var change = editor.ApplyNativeEdit(TextInputEdit.ReplaceRange(0, Text.Length, value, value.Length, value.Length));
        bool accepted = change == TextEditChange.Text || editor.Rejection == null;
        editor.BreakTyping();
        ApplyChange(change);
        return accepted;
    }

    private void SetOptions(TextInputOptions value)
    {
        if (options == value) return;
        options = value;
        SyncNativeTextInputState();
    }

    public bool SubmitOnEnter { get => options.SubmitOnEnter; set => SetOptions(options with { SubmitOnEnter = value }); }
    public bool AcceptsShiftEnter { get => options.AcceptsShiftEnter; set => SetOptions(options with { AcceptsShiftEnter = value }); }
    public TextKeyboardType KeyboardType { get => options.KeyboardType; set => SetOptions(options with { KeyboardType = value }); }
    public TextReturnKeyType ReturnKeyType { get => options.ReturnKeyType; set => SetOptions(options with { ReturnKeyType = value }); }
    public bool? AutoCorrect { get => options.AutoCorrect; set => SetOptions(options with { AutoCorrect = value }); }
    public bool? AutoCapitalize { get => options.AutoCapitalize; set => SetOptions(options with { AutoCapitalize = value }); }
    public bool? Suggestions { get => options.Suggestions; set => SetOptions(options with { Suggestions = value }); }

    public TextAlignment TextAlignment
    {
        get => alignment;
        set { if (alignment != value) { alignment = value; LayoutChanged(); } }
    }

    public UiTextWrapping TextWrapping
    {
        get => wrapping;
        set { if (wrapping != value) { wrapping = value; LayoutChanged(); } }
    }

    // With neither bound specified the original four-line natural height is retained.
    public int MinLines
    {
        get => minLines;
        set { minLines = Math.Max(0, value); InvalidateMeasure(); }
    }

    public int MaxLines
    {
        get => maxLines;
        set { maxLines = Math.Max(0, value); InvalidateMeasure(); }
    }

    private bool AutoHeight => Multiline && (minLines > 0 || maxLines > 0);

    public Color SelectionColor
    {
        get => selectionColor ?? new Color(FocusColor.Red, FocusColor.Green, FocusColor.Blue, 96);
        set { selectionColor = value; InvalidateVisual(); }
    }

    /// <summary>Zero disables blinking. Editing restarts the visible phase.</summary>
    public TimeSpan CaretBlinkInterval
    {
        get => blinkInterval;
        set
        {
            if (value < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(value));
            blinkInterval = value;
            ResetBlink();
            InvalidateVisual();
        }
    }

    private void ResetBlink()
    {
        caretHidden = false;
        nextBlink = 0;
    }

    private void UpdateBlink(double now)
    {
        if (!IsFocused || IsReadOnly || IsComposing || blinkInterval == TimeSpan.Zero) return;
        if (nextBlink > now) return;
        if (nextBlink != 0)
        {
            caretHidden = !caretHidden;
            InvalidateVisual();
        }
        nextBlink = now + blinkInterval.TotalSeconds;
    }

    public Image? PrefixIcon { get => prefixIcon; set { prefixIcon = value; LayoutChanged(); } }
    public Image? SuffixIcon { get => suffixIcon; set { suffixIcon = value; LayoutChanged(); } }
    public bool ClearButtonEnabled { get => clearButton; set { clearButton = value; LayoutChanged(); } }

    private void LayoutChanged()
    {
        InvalidateMeasure();
        SyncNativeTextInputState();
    }

    private bool ShowClear => ClearButtonEnabled && Text.Length > 0 && !IsReadOnly && !IsComposing;
    private float IconSize => Math.Max(1, Font?.LayoutHeight ?? 18);
    private float PrefixWidth => prefixIcon == null ? 0 : IconSize + 4;
    private float SuffixWidth => (suffixIcon == null ? 0 : IconSize + 4) + (ShowClear ? IconSize + 4 : 0);
    private UiRect ClearBounds => new(Bounds.Width - Padding.Right - IconSize, (Bounds.Height - IconSize) / 2, IconSize, IconSize);
}
