namespace WindEngine.Fonts.OpenType;

internal sealed partial class OpenTypeTables
{
    internal ReadOnlyMemory<float> Coordinates { get; }
    private readonly Dictionary<int, FontTable> substitutionFeatures, positioningFeatures;

    internal FontTable Feature(FontTable list, int index, bool positioning)
    {
        var alternates = positioning ? positioningFeatures : substitutionFeatures;
        return alternates != null && alternates.TryGetValue(index, out var alternative)
            ? alternative : list.Offset(6 + 6 * index);
    }

    private Dictionary<int, FontTable> AlternateFeatures(FontTable layout)
    {
        if (layout.Length < 14 || layout.Tag(0) != 0x00010001 || layout.U32(10) == 0) return null;
        var variations = layout.Slice(layout.U32(10));
        if (variations.U16(0) != 1) return null;
        for (int i = 0; i < variations.U32(4); i++)
        {
            int at = 8 + 8 * i, conditionOffset = variations.U32(at);
            if (conditionOffset != 0 && !Matches(variations.Slice(conditionOffset))) continue;
            int alternateOffset = variations.U32(at + 4);
            if (alternateOffset == 0) return null;
            var alternate = variations.Slice(alternateOffset);
            if (alternate.U16(0) != 1) continue;
            var result = new Dictionary<int, FontTable>();
            for (int k = 0; k < alternate.U16(4); k++)
                result.Add(alternate.U16(6 + 6 * k), alternate.Slice(alternate.U32(8 + 6 * k)));
            return result;
        }
        return null;
    }

    private bool Matches(FontTable conditions)
    {
        for (int i = 0; i < conditions.U16(0); i++)
        {
            var condition = conditions.Slice(conditions.U32(2 + 4 * i));
            if (condition.U16(0) != 1) return false;
            int axis = condition.U16(2);
            if (axis >= Coordinates.Length) return false;
            float coordinate = MathF.Floor(BclCompat.ReadAt(Coordinates.Span,axis) * 16384 + .5f);
            if (coordinate < condition.I16(4) || coordinate > condition.I16(6)) return false;
        }
        return true;
    }
}
