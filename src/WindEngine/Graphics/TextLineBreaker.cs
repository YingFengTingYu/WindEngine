using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WindEngine
{
    internal static partial class TextLineBreaker
    {
        internal static bool CanBreakBefore(string text, int previousIndex, int index)
        {
            Rune previousRune = Font.DecodeRune(text.AsSpan(previousIndex), out _);
            Rune currentRune = Font.DecodeRune(text.AsSpan(index), out _);
            int previous = previousRune.Value;
            int current = currentRune.Value;
            if (IsNonBreaking(previous) || IsNonBreaking(current))
            {
                return false;
            }

            if (IsBreakableSpace(text, previousIndex) || IsBreakableSpace(text, index))
            {
                return true;
            }

            // 避免左括号留在行尾、右括号及常见中日韩标点落在行首。
            UnicodeCategory previousCategory = Rune.GetUnicodeCategory(previousRune);
            UnicodeCategory currentCategory = Rune.GetUnicodeCategory(currentRune);
            if (previousCategory is UnicodeCategory.OpenPunctuation or UnicodeCategory.InitialQuotePunctuation || currentCategory is UnicodeCategory.ClosePunctuation or UnicodeCategory.FinalQuotePunctuation || (current <= char.MaxValue && "、。，．！？：；ー々ぁぃぅぇぉっゃゅょァィゥェォッャュョ".Contains((char)current)))
            {
                return false;
            }

            return previous is '-' or 0x2010 || IsCjk(previous) || IsCjk(current);
        }

        internal static bool IsBreakableSpace(string text, int index)
        {
            return char.IsWhiteSpace(text, index) && !IsNonBreaking(text[index]);
        }

        private static bool IsNonBreaking(int codePoint)
        {
            return codePoint is 0x00A0 or 0x202F or 0x2060 or 0xFEFF or 0x2011;
        }

        private static bool IsCjk(int codePoint)
        {
            return codePoint is >= 0x1100 and <= 0x11FF or >= 0x2E80 and <= 0x9FFF or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF or >= 0xFF66 and <= 0xFF9F or >= 0x20000 and <= 0x323AF;
        }
    }
}
