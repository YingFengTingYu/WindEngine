using WindEngine.Input;
using WindEngine.Text.Unicode;

namespace WindEngine.UI.TextEditing;

// Native input uses UTF-16 offsets in the original string, before line endings
// are normalized. Length limits are in UTF-16 units but never split a grapheme.
internal readonly record struct TextInputPolicy(bool Multiline, int MaxLength)
{
    internal string Accept(string value, int retainedLength = 0)
    {
        string normalized = Normalize(value);
        int limit = Math.Max(0, MaxLength - retainedLength);
        if (normalized.Length <= limit) return normalized;
        foreach (var (start, length) in UnicodeBreaks.Elements(normalized))
            if (start + length > limit) return normalized[..start];
        return normalized;
    }

    internal string Normalize(string value)
    {
        value ??= string.Empty;
        if (Multiline) return value.Replace("\r\n", "\n").Replace('\r', '\n');
        int length = TextInputState.GetSingleLineLength(value);
        return length == value.Length ? value : value[..length];
    }

    internal int MapOffset(string value, int offset, int acceptedLength)
    {
        if (!Multiline) return Math.Clamp(offset, 0, acceptedLength);
        int length = Math.Clamp(offset, 0, value.Length);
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
