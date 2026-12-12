using System.Numerics;
using WindEngine.Fonts.OpenType;

namespace WindEngine.Text.Shaping.OpenType;

internal sealed partial class OpenTypeShaper
{
    private Func<int, int> verticalOrigin;
    private bool horizontalRtl;
    private Dictionary<ShapedGlyph, ShapedGlyph> cursiveParents;

    private static int ValueSize(int format) => 2 * BitOperations.PopCount((uint)format);
    private void Adjust(ShapedGlyph glyph, FontTable table, int at, int format)
    {
        if ((format & 1) != 0) { glyph.X += table.I16(at); at += 2; }
        if ((format & 2) != 0) { glyph.Y += table.I16(at); at += 2; }
        if ((format & 4) != 0) { if (!vertical) glyph.Advance += table.I16(at); at += 2; }
        if ((format & 8) != 0) { if (vertical) glyph.VerticalAdjustment += table.I16(at); at += 2; }
        if ((format & 16) != 0) { glyph.X += font.LayoutDelta(table.Offset(at), pixelsPerEm); at += 2; }
        if ((format & 32) != 0) { glyph.Y += font.LayoutDelta(table.Offset(at), pixelsPerEm); at += 2; }
        if ((format & 64) != 0) { if (!vertical) glyph.Advance += font.LayoutDelta(table.Offset(at), pixelsPerEm); at += 2; }
        if ((format & 128) != 0 && vertical) glyph.VerticalAdjustment += font.LayoutDelta(table.Offset(at), pixelsPerEm);
    }

    private float Anchor(FontTable anchor, int coordinate) => anchor.I16(coordinate) +
        (anchor.U16(0) == 3 ? font.LayoutDelta(anchor.Offset(coordinate + 4), pixelsPerEm) : 0);

    private bool Position(FontTable lookup, FontTable sub, int type, int i, out int consumed)
    {
        consumed = 1;
        int format = sub.U16(0);
        var glyph = glyphs[i];
        int coverage = sub.Offset(2).Coverage(glyph.Id);
        if (coverage < 0) return false;
        if (type == 1)
        {
            int value = sub.U16(4);
            Adjust(glyph, sub, format == 1 ? 6 : 8 + coverage * ValueSize(value), value);
            return true;
        }
        if (type == 2)
        {
            int next = Step(lookup, i, 1);
            if (next >= glyphs.Count)
            {
                RecordPendingContext(next, glyph);
                return false;
            }
            if (!InputEnabled(next)) return false;
            int firstFormat = sub.U16(4), secondFormat = sub.U16(6);
            int stride = ValueSize(firstFormat) + ValueSize(secondFormat);
            FontTable pairs = sub;
            int at;
            if (format == 1)
            {
                pairs = sub.Offset(10 + coverage * 2);
                int low = 0, high = pairs.U16(0), right = glyphs[next].Id;
                while (low < high)
                {
                    int mid = (low + high) / 2;
                    if (pairs.U16(2 + mid * (stride + 2)) < right) low = mid + 1;
                    else high = mid;
                }
                if (low >= pairs.U16(0) || pairs.U16(2 + low * (stride + 2)) != right) return false;
                at = 4 + low * (stride + 2);
            }
            else if (format == 2)
            {
                int first = sub.Offset(8).Class(glyph.Id), second = sub.Offset(10).Class(glyphs[next].Id);
                if (first >= sub.U16(12) || second >= sub.U16(14)) return false;
                at = 16 + (first * sub.U16(14) + second) * stride;
            }
            else return false;
            Adjust(glyph, pairs, at, firstFormat);
            Adjust(glyphs[next], pairs, at + ValueSize(firstFormat), secondFormat);
            if (secondFormat != 0) consumed = next - i + 1;
            return true;
        }
        if (type == 3) return PositionCursive(lookup, sub, i, coverage);
        if (type is not (4 or 5 or 6)) return false;
        var baseCoverage = sub.Offset(4);
        int parent = i - 1, baseIndex = -1;
        while (parent >= 0)
        {
            // The mark and mkmk features treat ZWJ as a boundary during parent lookup.
            if (manualMarkJoiners && glyphs[parent + 1].FollowsHiddenJoiner) return false;
            if ((type == 6 || classes.Class(glyphs[parent].Id) != 3) && !Ignored(lookup, parent))
            {
                // A continuation can have its own attachment entry in the font.
                baseIndex = baseCoverage.Coverage(glyphs[parent].Id);
                if (baseIndex >= 0 || !IsExpansionContinuation(parent, type)) break;
                if (--remaining < 0) throw new InvalidDataException("OpenType lookup expansion or recursion limit exceeded.");
            }
            parent--;
        }
        if (baseIndex < 0) return false;
        var marks = sub.Offset(8);
        int markClass = marks.U16(2 + coverage * 4);
        var markAnchor = marks.Offset(4 + coverage * 4);
        int columns = sub.U16(6);
        if (markClass >= columns) return false;
        var bases = sub.Offset(10);
        if (type == 5)
        {
            bases = bases.Offset(2 + baseIndex * 2);
            int lastComponent = bases.U16(0) - 1;
            if (lastComponent < 0) return false;
            baseIndex = glyph.LigatureOwner == glyphs[parent] ? Math.Min(glyph.LigatureComponent, lastComponent) : lastComponent;
        }
        var baseAnchor = bases.Offset(2 + (baseIndex * columns + markClass) * 2);
        if (markAnchor.Empty || baseAnchor.Empty) return false;
        glyph.AttachedTo = glyphs[parent];
        glyph.X = Anchor(baseAnchor, 2) - Anchor(markAnchor, 2);
        glyph.Y = Anchor(baseAnchor, 4) - Anchor(markAnchor, 4);
        // Cross-stream placement uses the parent's position at this lookup. Later
        // lookups can move it independently. Only the advance axis follows the chain.
        cursiveParents?.Remove(glyph);
        float inheritedOffset = CursiveParentOffset(glyph.AttachedTo);
        if (vertical) glyph.X += glyph.AttachedTo.X + inheritedOffset;
        else glyph.Y += glyph.AttachedTo.Y + inheritedOffset;
        return true;
    }

    private bool IsExpansionContinuation(int index, int type)
    {
        var glyph = glyphs[index];
        if (type == 6 || !glyph.Multiplied || glyph.ExpansionIndex == 0) return false;
        // A ligature can consume the first output of a multiple substitution.
        if (type == 5) return true;
        if (index == 0) return false;
        var previous = glyphs[index - 1];
        return previous.ExpansionSource == glyph.ExpansionSource &&
            previous.ExpansionIndex + 1 == glyph.ExpansionIndex && classes.Class(previous.Id) != 3;
    }

    private bool PositionCursive(FontTable lookup, FontTable sub, int i, int coverage)
    {
        int count = sub.U16(4);
        if (sub.U16(0) != 1 || coverage >= count) return false;
        var glyph = glyphs[i];
        if (!sub.Offset(8 + 4 * coverage).Empty)
            RecordPendingContext(Step(lookup, i, 1), glyph);

        var entry = sub.Offset(6 + 4 * coverage);
        if (entry.Empty) return false;
        int previous = Step(lookup, i, -1);
        if (previous < 0 || !InputEnabled(previous)) return false;
        var before = glyphs[previous];
        int previousCoverage = sub.Offset(2).Coverage(before.Id);
        if (previousCoverage < 0 || previousCoverage >= count) return false;
        var exit = sub.Offset(8 + 4 * previousCoverage);
        if (exit.Empty) return false;

        float exitX = Anchor(exit, 2), exitY = Anchor(exit, 4);
        float entryX = Anchor(entry, 2), entryY = Anchor(entry, 4);
        if (vertical)
        {
            before.HasVerticalCursive = glyph.HasVerticalCursive = true;
            // Anchors use the design origin. Y advances are down from the vertical pen.
            before.VerticalCursiveAdvance = (before.BitmapVerticalOrigin?.Y ?? verticalOrigin(before.Id)) - before.Y - exitY;
            before.VerticalAdjustment = 0;
            float entryOffset = glyph.Y - (glyph.BitmapVerticalOrigin?.Y ?? verticalOrigin(glyph.Id)) + entryY;
            glyph.VerticalAdjustment += entryOffset;
            glyph.Y -= entryOffset;
        }
        else if (horizontalRtl)
        {
            before.Advance -= exitX + before.X;
            before.X = -exitX;
            glyph.Advance = entryX + glyph.X;
        }
        else
        {
            before.Advance = exitX + before.X;
            glyph.Advance -= entryX + glyph.X;
            glyph.X = -entryX;
        }

        // The lookup flag chooses which end stays on the baseline. The run
        // direction determines the advance and is independent of that flag.
        float offset = vertical ? exitX - entryX : exitY - entryY;
        if ((lookup.U16(2) & 1) == 0) AttachCursive(glyph, before, offset);
        else AttachCursive(before, glyph, -offset);
        return true;
    }

    private float CursiveOffset(ShapedGlyph glyph) => vertical ? glyph.X - glyph.VerticalOriginX : glyph.Y;

    private void SetCursiveOffset(ShapedGlyph glyph, float offset)
    {
        if (vertical) glyph.X = glyph.VerticalOriginX + offset;
        else glyph.Y = offset;
    }

    private void AttachCursive(ShapedGlyph child, ShapedGlyph parent, float offset)
    {
        cursiveParents ??= [];
        child.AttachedTo = null;
        // Keep the existing chain joined when a later lookup moves its root.
        if (cursiveParents.Remove(child, out var prior) && prior != parent)
        {
            var reversed = new Stack<(ShapedGlyph Child, ShapedGlyph Parent, float Offset)>();
            var current = child;
            do
            {
                SpendCursiveOperation();
                reversed.Push((prior, current, -CursiveOffset(current)));
                current = prior;
            } while (cursiveParents.Remove(current, out prior) && prior != parent && prior != child);
            while (reversed.TryPop(out var edge))
            {
                cursiveParents[edge.Child] = edge.Parent;
                edge.Child.AttachedTo = null;
                SetCursiveOffset(edge.Child, edge.Offset);
            }
        }
        cursiveParents[child] = parent;
        SetCursiveOffset(child, offset);
        if (cursiveParents.GetValueOrDefault(parent) == child)
        {
            cursiveParents.Remove(parent);
            SetCursiveOffset(parent, 0);
        }
    }

    private float CursiveParentOffset(ShapedGlyph glyph)
    {
        float offset = 0;
        if (cursiveParents == null) return offset;
        for (int links = 1; links < glyphs.Count && cursiveParents.TryGetValue(glyph, out var parent); links++)
        {
            SpendCursiveOperation();
            offset += CursiveOffset(parent);
            glyph = parent;
        }
        return offset;
    }

    private void FinishCursive()
    {
        if (cursiveParents == null) return;
        var chain = new Stack<ShapedGlyph>();
        foreach (var glyph in glyphs)
        {
            var root = glyph;
            // Removing each traversed link resolves a chain once and bounds cycles.
            while (cursiveParents.Remove(root, out var parent))
            {
                chain.Push(root);
                root = parent;
            }
            float offset = CursiveOffset(root) + root.VerticalCursiveOffset;
            while (chain.TryPop(out var child))
            {
                float parentOffset = offset;
                offset += CursiveOffset(child);
                if (vertical) child.VerticalCursiveOffset = parentOffset;
                else child.Y = offset;
            }
        }
    }

    private void SpendCursiveOperation()
    {
        if (--remaining < 0) throw new InvalidDataException("OpenType lookup expansion or recursion limit exceeded.");
    }
}
