namespace WindEngine.Input;

// Character-message sources may deliver the two code units of a scalar separately.
internal struct Utf16TextInput
{
    private char highSurrogate;

    internal void Reset() => highSurrogate = '\0';

    internal string Append(char codeUnit)
    {
        if (char.IsHighSurrogate(codeUnit))
        {
            highSurrogate = codeUnit;
            return null;
        }

        char leading = highSurrogate;
        Reset();
        if (!char.IsLowSurrogate(codeUnit)) return codeUnit.ToString();
        return leading == '\0' ? null : new string(stackalloc char[] { leading, codeUnit });
    }
}
