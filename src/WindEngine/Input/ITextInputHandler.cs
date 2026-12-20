using System;
using WindEngine.Text.Layout;

namespace WindEngine.Input
{
    /// <summary>
    /// Bridges a game-owned text editor to a platform input method.
    /// The game remains the authority for committed text and selection; the
    /// platform only reports printable text, edits and transient IME composition.
    /// Keyboard shortcuts remain key events and must not be encoded as control characters.
    /// </summary>
    public interface ITextInputHandler
    {
        bool Enabled { get; }

        /// <summary>Height obscured at the bottom of the drawable, in drawable pixels. Zero when unobstructed.</summary>
        int VirtualKeyboardHeight { get; }

        event EventHandler<TextInputReceivedEventArgs>? TextInput;
        event EventHandler<TextCompositionEventArgs>? TextComposition;
        void StartTextInput(TextInputState state);
        void UpdateTextInputState(TextInputState state);
        void StopTextInput();
    }

    /// <summary>
    /// Implemented by native editors which can replace an arbitrary range or
    /// move the selection instead of only emitting committed characters.
    /// </summary>
    public interface ITextInputEditHandler : ITextInputHandler
    {
        event EventHandler<TextInputEditEventArgs>? TextEdit;
    }

    /// <summary>Requests the software keyboard for an already active text input session.</summary>
    internal interface ISoftwareKeyboardHandler
    {
        bool RequestOnTouchRelease => false;
        void RequestSoftwareKeyboard(bool fromTouch);
    }

    public interface IClipboardHandler
    {
        string GetClipboardText();
        void SetClipboardText(string text);
    }

    /// <summary>Reports whether the platform actually accepted a clipboard write.</summary>
    public interface IAsyncClipboardHandler : IClipboardHandler
    {
        Task<bool> TrySetClipboardTextAsync(string text);
    }

    /// <summary>Reads the system clipboard on platforms that require asynchronous permission.</summary>
    public interface IAsyncClipboardReader : IClipboardHandler
    {
        Task<string?> TryGetClipboardTextAsync();
    }

    // Geometry of the displayed document (including any marked text), in drawable pixels.
    internal interface ITextInputGeometry
    {
        int CharacterIndexAt(double x, double y);
        (TextInputRectangle Rectangle, int End)? FirstRectangle(int start, int end);
    }

    public enum TextKeyboardType { Text, Number, Decimal, Phone, Email, Url }
    public enum TextReturnKeyType { Default, Done, Next, Go, Search, Send, Return }
    public enum SingleLineBreakMode { FirstLine, Space, Remove }

    /// <summary>Host hints. Null language options preserve the platform defaults.</summary>
    public readonly record struct TextInputOptions(
        TextKeyboardType KeyboardType = TextKeyboardType.Text,
        TextReturnKeyType ReturnKeyType = TextReturnKeyType.Default,
        bool? AutoCorrect = null, bool? AutoCapitalize = null, bool? Suggestions = null,
        bool SubmitOnEnter = false, bool AcceptsShiftEnter = false, SingleLineBreakMode SingleLineBreakMode = default);

    public readonly record struct TextInputRectangle(int X, int Y, int Width, int Height);
    public sealed class TextInputState
    {
        public TextInputState(string? text, int selectionAnchor, int selectionCaret, int maxLength, TextInputRectangle controlRectangle, TextInputRectangle caretRectangle)
            : this(text, selectionAnchor, selectionCaret, maxLength, controlRectangle, caretRectangle, false) { }

        public TextInputState(string? text, int selectionAnchor, int selectionCaret, int maxLength, TextInputRectangle controlRectangle, TextInputRectangle caretRectangle, bool multiline)
        {
            Multiline = multiline;
            Text = text ?? string.Empty;
            SelectionAnchor = NormalizeUtf16Index(Text, selectionAnchor);
            SelectionCaret = NormalizeUtf16Index(Text, selectionCaret);
            MaxLength = maxLength < 0 ? int.MaxValue : maxLength;
            ControlRectangle = controlRectangle;
            CaretRectangle = caretRectangle;
        }

        public string Text { get; }
        public int SelectionAnchor { get; }
        public int SelectionCaret { get; }
        public int SelectionStart => Math.Min(SelectionAnchor, SelectionCaret);
        public int SelectionEnd => Math.Max(SelectionAnchor, SelectionCaret);
        public int MaxLength { get; }
        public bool Multiline { get; }
        public bool IsSecure { get; init; }
        public TextInputOptions Options { get; init; }
        internal bool IsComposing { get; init; }
        internal WeakReference<ITextInputGeometry> GeometryReference { get; init; }
        internal ITextInputGeometry Geometry =>
            GeometryReference != null && GeometryReference.TryGetTarget(out var geometry) ? geometry : null;
        public TextInputRectangle ControlRectangle { get; }
        public TextInputRectangle CaretRectangle { get; }

        public static TextInputState CreateEmpty()
        {
            return new TextInputState(string.Empty, 0, 0, int.MaxValue, default, default);
        }

        public static int GetSingleLineLength(ReadOnlySpan<char> text)
        {
            for (int i = 0; i < text.Length; i++)
                if (TextLineBreaker.IsHardBreak(BclCompat.ReadAt(text,i))) return i;
            return text.Length;
        }

        public static int NormalizeUtf16Index(string? text, int index)
        {
            string value = text ?? string.Empty;
            int normalizedIndex = Math.Clamp(index, 0, value.Length);
            if (normalizedIndex > 0 && normalizedIndex < value.Length && char.IsHighSurrogate(value[normalizedIndex - 1]) && char.IsLowSurrogate(value[normalizedIndex]))
            {
                normalizedIndex--;
            }

            return normalizedIndex;
        }

        public static string TruncateUtf16(string? text, int maximumLength)
        {
            string value = text ?? string.Empty;
            if (maximumLength < 0 || value.Length <= maximumLength)
            {
                return value;
            }

            int length = NormalizeUtf16Index(value, maximumLength);
            return value.Substring(0, length);
        }

        public static int RemapReplacementIndex(int index, int replacementStart, int requestedLength, int acceptedLength)
        {
            if (index <= replacementStart || requestedLength == acceptedLength)
            {
                return index;
            }

            int requestedEnd = replacementStart + requestedLength;
            if (index <= requestedEnd)
            {
                return replacementStart + Math.Min(index - replacementStart, acceptedLength);
            }

            return index - (requestedLength - acceptedLength);
        }
    }

    public enum TextInputEditKind
    {
        ReplaceRange,
        SetSelection
    }

    public sealed class TextInputEdit
    {
        private TextInputEdit(TextInputEditKind kind, int replacementStart, int replacementEnd, string text, int selectionAnchor, int selectionCaret)
        {
            Kind = kind;
            ReplacementStart = replacementStart;
            ReplacementEnd = replacementEnd;
            Text = text ?? string.Empty;
            SelectionAnchor = selectionAnchor;
            SelectionCaret = selectionCaret;
        }

        public TextInputEditKind Kind { get; }
        public int ReplacementStart { get; }
        public int ReplacementEnd { get; }
        public string Text { get; }
        public int SelectionAnchor { get; }
        public int SelectionCaret { get; }

        public static TextInputEdit ReplaceRange(int replacementStart, int replacementEnd, string text, int selectionAnchor, int selectionCaret)
        {
            return new TextInputEdit(TextInputEditKind.ReplaceRange, replacementStart, replacementEnd, text, selectionAnchor, selectionCaret);
        }

        public static TextInputEdit SetSelection(int selectionAnchor, int selectionCaret)
        {
            return new TextInputEdit(TextInputEditKind.SetSelection, 0, 0, string.Empty, selectionAnchor, selectionCaret);
        }
    }

    public sealed class TextInputEditEventArgs : EventArgs
    {
        public TextInputEditEventArgs(TextInputEdit edit)
        {
            Edit = edit ?? throw new ArgumentNullException(nameof(edit));
            AcceptedState = TextInputState.CreateEmpty();
        }

        public TextInputEdit Edit { get; }
        public TextInputState AcceptedState { get; set; }
    }

    public sealed class TextCompositionEventArgs : EventArgs
    {
        internal (int Start, int End)? ReplacementRange { get; init; }

        public TextCompositionEventArgs(string? text, int selectionStart, int selectionLength)
        {
            Text = text ?? string.Empty;
            SelectionStart = TextInputState.NormalizeUtf16Index(Text, selectionStart);
            int requestedEnd = (int)Math.Clamp((long)selectionStart + Math.Max(0, selectionLength), 0L, Text.Length);
            int selectionEnd = TextInputState.NormalizeUtf16Index(Text, requestedEnd);
            SelectionLength = Math.Max(0, selectionEnd - SelectionStart);
        }

        public string Text { get; }
        public int SelectionStart { get; }
        public int SelectionLength { get; }
    }

    public sealed class TextInputReceivedEventArgs : EventArgs
    {
        public TextInputReceivedEventArgs(char character) : this(character.ToString())
        {
        }

        public TextInputReceivedEventArgs(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                throw new ArgumentException("Committed text cannot be null or empty.", nameof(text));
            }

            Text = text;
        }

        public string Text { get; }
        public char Character => Text[0];
    }
}
