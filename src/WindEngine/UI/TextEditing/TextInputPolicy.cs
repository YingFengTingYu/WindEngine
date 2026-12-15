using WindEngine.Input;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;
using WindEngine.UI.Controls;

namespace WindEngine.UI.TextEditing;

// Native input uses UTF-16 offsets in the original string, before line endings
// are normalized. Length limits are in UTF-16 units but never split a grapheme.
internal readonly record struct TextInputPolicy(bool Multiline, int MaxLength, SingleLineBreakMode BreakMode = default)
{
    internal string Accept(string value, int retainedLength, out TextRejection? rejection)
    {
        string normalized = Normalize(value);
        rejection = !Multiline && BreakMode == SingleLineBreakMode.FirstLine && normalized.Length < value.Length
            ? TextRejection.LineBreak : null;
        int limit = Math.Max(0, MaxLength - retainedLength);
        if (normalized.Length <= limit) return normalized;
        rejection = TextRejection.LengthLimit;
        foreach (var (start, length) in UnicodeBreaks.Elements(normalized))
            if (start + length > limit) return normalized[..start];
        return normalized;
    }

    internal string Normalize(string value)
    {
        value ??= string.Empty;
        if (Multiline) return value.Replace("\r\n", "\n").Replace('\r', '\n');
        int length = TextInputState.GetSingleLineLength(value);
        if (length == value.Length) return value;
        if (BreakMode == SingleLineBreakMode.FirstLine) return value[..length];
        var result = new System.Text.StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (!TextLineBreaker.IsHardBreak(value[i])) result.Append(value[i]);
            else
            {
                if (BreakMode == SingleLineBreakMode.Space) result.Append(' ');
                if (value[i] == '\r' && i + 1 < value.Length && value[i + 1] == '\n') i++;
            }
        }
        return result.ToString();
    }

    internal int MapOffset(string value, int offset, int acceptedLength)
    {
        int length = Math.Clamp(offset, 0, value.Length);
        if (!Multiline) return Math.Min(acceptedLength, BreakMode == SingleLineBreakMode.FirstLine
            ? length : Normalize(value[..length]).Length);
        var prefix = value.AsSpan(0, length);
        int pair;
        while ((pair = prefix.IndexOf("\r\n", StringComparison.Ordinal)) >= 0)
        {
            length--;
            prefix = prefix[(pair + 2)..];
        }
        return Math.Min(length, acceptedLength);
    }
}
