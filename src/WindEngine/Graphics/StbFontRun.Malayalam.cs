namespace WindEngine;

internal sealed partial class StbFontRun
{
    private static IndicSyllablePart MalayalamCategory(int scalar) => scalar switch
    {
        >= 0x0d15 and <= 0x0d3a or >= 0x0d54 and <= 0x0d56 or >= 0x0d7a and <= 0x0d7f => IndicSyllablePart.Consonant,
        >= 0x0d05 and <= 0x0d0c or >= 0x0d0e and <= 0x0d10 or >= 0x0d12 and <= 0x0d14 or >= 0x0d5f and <= 0x0d61 => IndicSyllablePart.Vowel,
        0x0d04 or >= 0x0d66 and <= 0x0d6f => IndicSyllablePart.Placeholder,
        0x0d3d => IndicSyllablePart.Symbol,
        0x0d4d => IndicSyllablePart.Virama,
        0x0d4e => IndicSyllablePart.Repha,
        0x200d => IndicSyllablePart.Joiner,
        0x200c => IndicSyllablePart.NonJoiner,
        >= 0x0d46 and <= 0x0d48 => IndicSyllablePart.Left,
        0x0d3b or 0x0d3c => IndicSyllablePart.Above,
        >= 0x0d41 and <= 0x0d44 or 0x0d62 or 0x0d63 => IndicSyllablePart.Below,
        >= 0x0d3e and <= 0x0d40 or >= 0x0d4a and <= 0x0d4c or 0x0d57 => IndicSyllablePart.Right,
        >= 0x0d00 and <= 0x0d03 => IndicSyllablePart.Modifier,
        _ => IndicSyllableCommonCategory(scalar)
    };

    // OpenType applies the left and right parts in separate positions even when
    // canonical normalization has combined them into a single vowel sign.
    private static void ExpandMalayalamVowels(List<ShapedGlyph> glyphs, StbFontFace face)
    {
        List<ShapedGlyph> expanded = null;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            (int left, int right) = glyph.Scalar switch
            {
                0x0d4a => (0x0d46, 0x0d3e),
                0x0d4b => (0x0d47, 0x0d3e),
                0x0d4c => (0x0d46, 0x0d57),
                _ => default
            };
            if (left != 0)
            {
                int leftId = face.FindGlyph(left), rightId = face.FindGlyph(right);
                if (leftId != 0 && rightId != 0)
                {
                    expanded ??= glyphs.GetRange(0, i);
                    expanded.Add(new(leftId, left, glyph.Start, glyph.End));
                    glyph.Scalar = right;
                    glyph.Id = rightId;
                }
            }
            expanded?.Add(glyph);
        }
        if (expanded == null) return;
        glyphs.Clear();
        glyphs.AddRange(expanded);
    }

    private static void FinishMalayalamSyllable(List<ShapedGlyph> glyphs, int start, int end, int virama)
    {
        bool ExplicitVirama(int i) => glyphs[i].Scalar == 0x0d4d && glyphs[i].Id == virama && (glyphs[i].ComponentCount == 1 || glyphs[i].Multiplied);
        bool JoinerAt(int i) => IndicIsJoiner(MalayalamCategory(glyphs[i].Scalar));
        int baseIndex = start;
        while (baseIndex < end && glyphs[baseIndex].IndicSyllablePosition < IndicSyllablePosition.Base) baseIndex++;
        bool tryPref = true;
        for (int i = baseIndex + 1; i < end; i++)
        {
            if ((glyphs[i].IndicSyllableMask & IndicSyllableMask.PreBase) == 0) continue;
            if (glyphs[i].ComponentCount == 1 || glyphs[i].Multiplied)
            {
                // A contextual lookup can block the normally supported pre-base
                // form. The following full consonant becomes the visual base.
                while (i < end && ExplicitVirama(i)) i++;
                baseIndex = i;
                tryPref = false;
                if (baseIndex < end) glyphs[baseIndex].IndicSyllablePosition = IndicSyllablePosition.Base;
            }
            break;
        }
        for (int i = baseIndex + 1; i < end; i++)
        {
            while (i < end && JoinerAt(i)) i++;
            if (i == end || !ExplicitVirama(i)) break;
            i++;
            while (i < end && JoinerAt(i)) i++;
            if (i == end || MalayalamCategory(glyphs[i].Scalar) != IndicSyllablePart.Consonant || glyphs[i].IndicSyllablePosition != IndicSyllablePosition.BelowBase) break;
            baseIndex = i;
            glyphs[baseIndex].IndicSyllablePosition = IndicSyllablePosition.Base;
        }
        if (baseIndex < end && baseIndex > start && glyphs[baseIndex].IndicSyllablePosition > IndicSyllablePosition.Base) baseIndex--;
        if (baseIndex == end && glyphs[end - 1].Scalar == 0x200d) baseIndex--;
        while (baseIndex > start && baseIndex < end && ExplicitVirama(baseIndex)) baseIndex--;

        // Pre-base matras are drawn beside the actual base after half and conjunct forms.
        var baseGlyph = baseIndex < end ? glyphs[baseIndex] : null;
        int matraTarget = baseIndex == end ? end - 2 : baseIndex - 1;
        if (matraTarget >= start && glyphs[matraTarget].IndicSyllablePosition != IndicSyllablePosition.Left)
            for (int i = matraTarget - 1; i >= start; i--)
                if (glyphs[i].IndicSyllablePosition == IndicSyllablePosition.Left) MoveGlyphInSyllable(glyphs, i, matraTarget--);
        if (baseGlyph != null) baseIndex = glyphs.IndexOf(baseGlyph, start, end - start);

        // Dot reph is encoded in logical order. The shaper moves the existing
        // glyph after the main consonant unless the font already ligated it.
        if (glyphs[start].IndicSyllablePosition == IndicSyllablePosition.Reph && (glyphs[start].ComponentCount == 1 || glyphs[start].Multiplied) &&
            (baseGlyph == null || IndicIsBase(MalayalamCategory(baseGlyph.Scalar))))
        {
            int target = start + 1;
            while (target < baseIndex && !ExplicitVirama(target)) target++;
            if (target < baseIndex)
            {
                if (target + 1 < baseIndex && JoinerAt(target + 1)) target++;
            }
            else if (baseIndex == end)
            {
                target = end - 1;
                while (target > start && glyphs[target].IndicSyllablePosition == IndicSyllablePosition.Modifier) target--;
            }
            else
            {
                target = baseIndex;
                while (target + 1 < end && glyphs[target + 1].IndicSyllablePosition <= IndicSyllablePosition.Base) target++;
            }
            MoveGlyphInSyllable(glyphs, start, target);
            if (baseGlyph != null) baseIndex = glyphs.IndexOf(baseGlyph, start, end - start);
        }
        if (tryPref)
            for (int i = baseIndex + 1; i < end; i++)
            {
                var glyph = glyphs[i];
                if ((glyph.IndicSyllableMask & IndicSyllableMask.PreBase) == 0) continue;
                if (glyph.ComponentCount > 1 && !glyph.Multiplied)
                {
                    int to = baseIndex;
                    if (to > start && ExplicitVirama(to - 1) && JoinerAt(to)) to++;
                    MoveGlyphInSyllable(glyphs, i, to);
                }
                break;
            }
    }
}
