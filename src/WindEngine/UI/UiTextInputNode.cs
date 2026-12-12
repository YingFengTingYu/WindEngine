using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Unicode;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI;

public partial class UiTextInputNode : HoverableUiNode, ITextInputGeometry
{
    protected override MouseCursorType HoverCursorType => MouseCursorType.Text;

    private Color borderColor = new(26, 34, 44, 255);
    private Color cursorColor = Color.White;
    private Color disabledColor = new(38, 42, 48, 190);
    private Color fillColor = new(30, 42, 54, 230);
    private Font font;
    private Color focusColor = new(255, 236, 120, 255);
    private UiThickness padding = new(8f, 6f);
    private string placeholder = string.Empty;
    private Color placeholderColor = new(190, 198, 206, 190);
    private Color textColor = Color.White;
    private readonly TextEditorState editor = new();
    private readonly TextEditorLayout view = new();

    public UiTextInputNode()
    {
        Focusable = true;
        HitTestMode = UiHitTestMode.Self;
    }

    public string Text { get => editor.Text; set => SetText(value, true); }

    public string Placeholder
    {
        get => this.placeholder;
        set
        {
            string newValue = value ?? string.Empty;
            if (this.placeholder == newValue)
            {
                return;
            }

            this.placeholder = newValue;
            InvalidateVisual();
        }
    }

    public Font Font
    {
        get => this.font;
        set
        {
            if (this.font == value)
            {
                return;
            }

            this.font = value;
            InvalidateMeasure();
            SyncNativeTextInputState();
        }
    }

    public Color TextColor
    {
        get => this.textColor;
        set
        {
            if (this.textColor == value)
            {
                return;
            }

            this.textColor = value;
            InvalidateVisual();
        }
    }

    public Color PlaceholderColor
    {
        get => this.placeholderColor;
        set
        {
            if (this.placeholderColor == value)
            {
                return;
            }

            this.placeholderColor = value;
            InvalidateVisual();
        }
    }

    public Color FillColor
    {
        get => this.fillColor;
        set
        {
            this.fillColor = value;
            InvalidateVisual();
        }
    }

    public Color DisabledColor
    {
        get => this.disabledColor;
        set
        {
            this.disabledColor = value;
            InvalidateVisual();
        }
    }

    public Color BorderColor
    {
        get => this.borderColor;
        set
        {
            this.borderColor = value;
            InvalidateVisual();
        }
    }

    public Color FocusColor
    {
        get => this.focusColor;
        set
        {
            this.focusColor = value;
            InvalidateVisual();
        }
    }

    public Color CursorColor
    {
        get => this.cursorColor;
        set
        {
            this.cursorColor = value;
            InvalidateVisual();
        }
    }

    public UiThickness Padding
    {
        get => this.padding;
        set
        {
            if (this.padding == value)
            {
                return;
            }

            this.padding = value;
            InvalidateMeasure();
            SyncNativeTextInputState();
        }
    }

    public TextCaret Caret => editor.Selection.Caret;
    public TextCaret SelectionAnchor => editor.Selection.Anchor;
    public int CursorIndex => Caret.Offset;
    public int SelectionStart => SelectionAnchor.Offset;
    private bool HasSelection => !editor.Selection.IsEmpty;
    internal bool IsComposing => editor.Composition.Active;

    public int MaxLength
    {
        get => editor.MaxLength;
        set
        {
            if (MaxLength == Math.Max(0, value)) return;
            var change = editor.SetMaxLength(value);
            if (change == TextEditChange.None) SyncNativeTextInputState();
            else ApplyChange(change);
        }
    }

    public char PasswordChar
    {
        get => editor.PasswordChar;
        set
        {
            if (PasswordChar == value) return;
            editor.SetPasswordChar(value);
            pendingCut = null;
            pendingPaste = null;
            InvalidateVisual();
            SyncNativeTextInputState();
        }
    }

    public bool Multiline
    {
        get => editor.Multiline;
        set
        {
            if (Multiline == value) return;
            characterInput.Reset();
            var change = editor.SetMultiline(value);
            view.ResetScroll();
            ApplyChange(change);
            InvalidateMeasure();
            SyncNativeTextInputState();
        }
    }

    public event Action<UiTextInputNode, string> TextChanged;
    public event Action<UiTextInputNode, string> Submitted;

    public void SetText(string value, bool notify)
    {
        characterInput.Reset();
        ApplyChange(editor.SetText(value), notify);
    }

    public void SetCursorIndex(int cursorIndex) => SetSelection(cursorIndex, cursorIndex);

    public void SetSelection(int start, int end)
    {
        if (start == SelectionStart && end == CursorIndex) return;
        SetSelection(new TextCaret(start), new TextCaret(end));
    }

    public void SetSelection(TextCaret start, TextCaret end)
    {
        view.PreferredColumn = null;
        ApplyChange(editor.SetSelection(new(start, end)));
    }

    internal void InsertText(string value)
    {
        characterInput.Reset();
        ApplyChange(editor.Insert(value));
    }

    public bool Undo() => FinishHistoryEdit(editor.Undo());
    public bool Redo() => FinishHistoryEdit(editor.Redo());

    // Undo and redo synchronize the native selection before invoking application handlers.
    private bool FinishHistoryEdit(bool restored)
    {
        if (restored) ApplyChange(TextEditChange.Text, syncBeforeNotify: true);
        return restored;
    }

    // The UI owns notifications and asynchronous host operations. A single document
    // edit publishes one change, even if it also moved the selection or ended preedit.
    private void ApplyChange(TextEditChange change, bool notify = true, bool syncBeforeNotify = false)
    {
        if (change == TextEditChange.None) return;
        if (change is TextEditChange.Text or TextEditChange.Selection)
        {
            characterInput.Reset();
            pendingCut = null;
            pendingPaste = null;
            view.PreferredColumn = null;
        }
        InvalidateVisual();
        if (syncBeforeNotify) SyncNativeTextInputState();
        if (change == TextEditChange.Text && notify)
        {
            if (!editor.Secure) NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
        }
        if (!syncBeforeNotify) SyncNativeTextInputState();
    }

    private UiRect InnerRect => new(Padding.Left, Padding.Top,
        Math.Max(0f, Bounds.Width - Padding.Horizontal), Math.Max(0f, Bounds.Height - Padding.Vertical));

    private DictionaryLineBreaks DictionaryBreaks =>
        Font?.DictionaryBreaks ?? Services?.Render?.DictionaryBreaks ?? DictionaryLineBreaks.Standalone;

    private TextEditorLayout PrepareLayout()
    {
        view.Prepare(editor, Font, InnerRect, DictionaryBreaks);
        return view;
    }

    public override AccessibilityInfo GetAccessibilityInfo()
    {
        // 密码只暴露字段身份；不向输出后端、日志或重复朗读缓存传递密码。
        return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(string.IsNullOrEmpty(AccessibleName) ? Placeholder : AccessibleName, AccessibilityRole.TextInput, PasswordChar == '\0' ? Text : null, AccessibleDescription, Password: PasswordChar != '\0');
    }

    public void ApplyStyle(UiStyle style)
    {
        if (style == null)
        {
            throw new ArgumentNullException(nameof(style));
        }

        Font = style.Font ?? Font;
        TextColor = style.TextColor;
        FillColor = style.NormalColor;
        FocusColor = style.FocusColor;
        BorderColor = style.BorderColor.Alpha > 0 ? style.BorderColor : BorderColor;
        if (style.Padding != UiThickness.Zero)
        {
            Padding = style.Padding;
        }
    }

    protected internal override void CollectLayoutFonts(Action<Font> collect) => collect(Font);

    protected override UiSize MeasureSelf(UiSize availableSize)
    {
        UiSize naturalSize = GetNaturalSize();
        bool stretchX = Layout.AnchorMin.X != Layout.AnchorMax.X || Layout.HorizontalAlignment == UiHorizontalAlignment.Stretch;
        bool stretchY = Layout.AnchorMin.Y != Layout.AnchorMax.Y || Layout.VerticalAlignment == UiVerticalAlignment.Stretch;
        float width = Layout.Width ?? (stretchX ? availableSize.Width : naturalSize.Width);
        float height = Layout.Height ?? (stretchY ? availableSize.Height : naturalSize.Height);
        return new UiSize(ClampSize(width, Layout.MinWidth, Layout.MaxWidth), ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
    }

    protected override void ArrangeChildren()
    {
        base.ArrangeChildren();
        SyncNativeTextInputState();
    }

    private UiSize GetNaturalSize()
    {
        float textHeight = Font?.LayoutHeight ?? 18f;
        return new UiSize(220f, textHeight * (Multiline ? 4 : 1) + Padding.Vertical);
    }

    private static float ClampSize(float size, float? minimum, float? maximum)
    {
        float result = Math.Max(0f, size);
        if (minimum.HasValue)
        {
            result = Math.Max(result, minimum.Value);
        }

        if (maximum.HasValue)
        {
            result = Math.Min(result, maximum.Value);
        }

        return Math.Max(0f, result);
    }
}
