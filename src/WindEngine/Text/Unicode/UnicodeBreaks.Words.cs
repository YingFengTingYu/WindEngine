using System.Globalization;
using System.Text;
using static WindEngine.Text.Unicode.WordClass;

namespace WindEngine.Text.Unicode;

internal enum WordClass : byte
{
    Other, CR, LF, Newline, Extend, Format, ZWJ, WSegSpace, ALetter, HebrewLetter, Numeric, Katakana,
    ExtendNumLet, MidLetter, MidNum, MidNumLet, SingleQuote, DoubleQuote, RegionalIndicator
}

internal sealed partial class UnicodeTextData
{
    // Older engine catalogs do not include Word_Break. Keep basic selection usable with those catalogs.
    private static WordClass LegacyWordBreak(int scalar) => Grapheme(scalar) switch
    {
        GraphemeClass.CR => CR,
        GraphemeClass.LF => LF,
        GraphemeClass.Extend or GraphemeClass.SpacingMark => Extend,
        GraphemeClass.ZWJ => ZWJ,
        GraphemeClass.RI => RegionalIndicator,
        _ => scalar switch
        {
            '\v' or '\f' or 0x85 or 0x2028 or 0x2029 => Newline,
            '\'' or 0x2019 => SingleQuote,
            '"' => DoubleQuote,
            '.' => MidNumLet,
            ',' => MidNum,
            _ => Rune.GetUnicodeCategory(new Rune(scalar)) switch
            {
                UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
                UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber => ALetter,
                UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber => Numeric,
                UnicodeCategory.ConnectorPunctuation => ExtendNumLet,
                UnicodeCategory.Format => Format,
                UnicodeCategory.SpaceSeparator => WSegSpace,
                _ => Other
            }
        }
    };
}

internal static partial class UnicodeBreaks
{
    private readonly record struct WordElement(int Offset, WordClass Class, bool Pictographic);

    // The default Unicode word boundaries. Editors additionally restrict these offsets to whole graphemes.
    internal static bool[] WordBoundaries(string text)
    {
        var boundaries = new bool[text.Length + 1];
        boundaries[0] = boundaries[^1] = true;
        if (text.Length < 2) return boundaries;

        var elements = new WordElement[text.Length];
        int count = 0;
        for (int at = 0; at < text.Length;)
        {
            int scalar = UnicodeScalar.DecodeRune(text.AsSpan(at), out int consumed).Value;
            elements[count++] = new(at, UnicodeTextData.WordBreak(scalar), UnicodeTextData.Pictographic(scalar));
            at += consumed;
        }

        WordClass previous = elements[0].Class, beforePrevious = Other;
        int indicators = previous == RegionalIndicator ? 1 : 0;
        for (int i = 1; i < count; i++)
        {
            var element = elements[i];
            WordClass rawPrevious = elements[i - 1].Class, current = element.Class;
            boundaries[element.Offset] = !KeepsWord(elements.AsSpan(i + 1, count - i - 1), element,
                rawPrevious, previous, beforePrevious, indicators);
            if (WordIgnored(current) && !WordNewline(rawPrevious)) continue;
            beforePrevious = previous;
            previous = current;
            indicators = current == RegionalIndicator ? indicators + 1 : 0;
        }
        return boundaries;
    }

    private static bool KeepsWord(ReadOnlySpan<WordElement> rest, WordElement element, WordClass rawPrevious,
        WordClass previous, WordClass beforePrevious, int indicators)
    {
        WordClass current = element.Class;
        // WB3 through WB4 use adjacent code points, before ignoring marks and format controls.
        if (rawPrevious == CR && current == LF) return true;
        if (WordNewline(rawPrevious) || WordNewline(current)) return false;
        if (rawPrevious == ZWJ && element.Pictographic || rawPrevious == WSegSpace && current == WSegSpace || WordIgnored(current))
            return true;

        // WB5 through WB16 use the surrounding significant code points.
        if (WordLetter(previous) && WordLetter(current) || previous == HebrewLetter && current == SingleQuote ||
            previous == Numeric && (current == Numeric || WordLetter(current)) || WordLetter(previous) && current == Numeric ||
            previous == Katakana && current == Katakana || WordJoinable(previous) && current == ExtendNumLet ||
            previous == ExtendNumLet && WordJoinable(current)) return true;

        if (WordLetter(current) && WordLetter(beforePrevious) && LetterPunctuation(previous) ||
            current == HebrewLetter && beforePrevious == HebrewLetter && previous == DoubleQuote ||
            current == Numeric && beforePrevious == Numeric && NumberPunctuation(previous)) return true;

        if (LetterPunctuation(current) && WordLetter(previous) && WordLetter(NextWordClass(rest)) ||
            current == DoubleQuote && previous == HebrewLetter && NextWordClass(rest) == HebrewLetter ||
            NumberPunctuation(current) && previous == Numeric && NextWordClass(rest) == Numeric) return true;

        return current == RegionalIndicator && (indicators & 1) != 0;
    }

    private static WordClass NextWordClass(ReadOnlySpan<WordElement> elements)
    {
        foreach (var element in BclCompat.ReadOnlyItems(elements))
            if (!WordIgnored(element.Class)) return element.Class;
        return Other;
    }

    private static bool WordIgnored(WordClass value) => value is Extend or Format or ZWJ;
    private static bool WordNewline(WordClass value) => value is CR or LF or Newline;
    private static bool WordLetter(WordClass value) => value is ALetter or HebrewLetter;
    private static bool WordJoinable(WordClass value) => WordLetter(value) || value is Numeric or Katakana or ExtendNumLet;
    private static bool LetterPunctuation(WordClass value) => value is MidLetter or MidNumLet or SingleQuote;
    private static bool NumberPunctuation(WordClass value) => value is MidNum or MidNumLet or SingleQuote;
}
