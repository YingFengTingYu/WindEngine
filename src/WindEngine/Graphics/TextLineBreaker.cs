using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WindEngine
{
    internal static class TextLineBreaker
    {
        public static List<string> Wrap(string text, Font font, float width, int maxLines = int.MaxValue)
        {
            List<string> lines = [];
            if (font == null || maxLines <= 0)
            {
                return lines;
            }

            foreach (string paragraph in (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (lines.Count >= maxLines)
                {
                    break;
                }

                if (width <= 0f || font.StringWidth(paragraph) <= width)
                {
                    lines.Add(paragraph);
                    continue;
                }

                AddParagraph(lines, paragraph, font, width, maxLines);
            }

            return lines;
        }

        private static void AddParagraph(List<string> lines, string paragraph, Font font, float width, int maxLines)
        {
            // 按文本元素移动，不能拆开代理对、组合重音或 Emoji 连接序列。
            int[] elements = StringInfo.ParseCombiningCharacters(paragraph);
            int start = 0;
            int initialLineCount = lines.Count;
            while (start < elements.Length && lines.Count < maxLines)
            {
                while (start < elements.Length && IsBreakableSpace(paragraph, elements[start]))
                {
                    start++;
                }

                if (start == elements.Length)
                {
                    break;
                }

                int end = start;
                int lastBreak = -1;
                for (; end < elements.Length; end++)
                {
                    if (end > start && CanBreakBefore(paragraph, elements[end - 1], elements[end]))
                    {
                        lastBreak = end;
                    }

                    int next = end + 1 < elements.Length ? elements[end + 1] : paragraph.Length;
                    if (font.StringWidth(paragraph[elements[start]..next]) > width)
                    {
                        // 整词移至下一行；只有一个词本身超宽时才按文本元素拆分。
                        end = end == start ? end + 1 : lastBreak > start ? lastBreak : end;
                        break;
                    }
                }

                int lineEnd = end < elements.Length ? elements[end] : paragraph.Length;
                while (lineEnd > elements[start] && IsBreakableSpace(paragraph, lineEnd - 1))
                {
                    lineEnd--;
                }

                lines.Add(paragraph[elements[start]..lineEnd]);
                start = end;
            }

            if (lines.Count == initialLineCount)
            {
                lines.Add(string.Empty);
            }
        }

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
