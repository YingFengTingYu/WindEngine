using System.Numerics;

namespace WindEngine;

internal sealed partial class OpenTypeShaper
{
    private Func<int, int> verticalOrigin;
    private Dictionary<ShapedGlyph, ShapedGlyph> verticalCursiveParents;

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
        if (type == 3)
        {
            if (vertical) return PositionVerticalCursive(lookup, sub, i, coverage);
            int next = Step(lookup, i, 1);
            if (next >= glyphs.Count || !InputEnabled(next)) return false;
            int nextCoverage = sub.Offset(2).Coverage(glyphs[next].Id);
            if (nextCoverage < 0) return false;
            var exit = sub.Offset(8 + 4 * coverage);
            var entry = sub.Offset(6 + 4 * nextCoverage);
            if (exit.Empty || entry.Empty) return false;
            if ((lookup.U16(2) & 1) == 0)
            {
                glyph.Advance = glyph.X + Anchor(exit, 2);
                float x = Anchor(entry, 2);
                glyphs[next].Advance -= x;
                glyphs[next].X -= x;
                glyphs[next].Y = glyph.Y + Anchor(exit, 4) - Anchor(entry, 4);
            }
            else
            {
                glyphs[next].Advance = Anchor(entry, 2) + glyphs[next].X;
                float x = Anchor(exit, 2);
                glyph.Advance -= x;
                glyph.X -= x;
                glyph.Y = glyphs[next].Y + Anchor(entry, 4) - Anchor(exit, 4);
            }
            return true;
        }
        if (type is not (4 or 5 or 6)) return false;
        int parent = i - 1;
        while (parent >= 0)
        {
            // The mark and mkmk features treat ZWJ as a boundary during parent lookup.
            if (manualMarkJoiners && glyphs[parent + 1].FollowsHiddenJoiner) return false;
            if ((type == 6 || classes.Class(glyphs[parent].Id) != 3) && !Ignored(lookup, parent)) break;
            parent--;
        }
        if (parent < 0) return false;
        int baseIndex = sub.Offset(4).Coverage(glyphs[parent].Id);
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
        if (vertical)
        {
            verticalCursiveParents?.Remove(glyph);
            glyph.X += glyph.AttachedTo.X + VerticalCursiveParentOffset(glyph.AttachedTo);
        }
        else glyph.Y += glyph.AttachedTo.Y;
        return true;
    }

    private bool PositionVerticalCursive(FontTable lookup, FontTable sub, int i, int coverage)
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

        before.HasVerticalCursive = glyph.HasVerticalCursive = true;
        // Anchors use the design origin. Y advances are down from the vertical pen.
        before.VerticalCursiveAdvance = (before.BitmapVerticalOrigin?.Y ?? verticalOrigin(before.Id)) - before.Y - Anchor(exit, 4);
        before.VerticalAdjustment = 0;
        float entryOffset = glyph.Y - (glyph.BitmapVerticalOrigin?.Y ?? verticalOrigin(glyph.Id)) + Anchor(entry, 4);
        glyph.VerticalAdjustment += entryOffset;
        glyph.Y -= entryOffset;

        // The flag chooses which end stays on the baseline; the run still advances down.
        float offset = Anchor(exit, 2) - Anchor(entry, 2);
        if ((lookup.U16(2) & 1) == 0) AttachVerticalCursive(glyph, before, offset);
        else AttachVerticalCursive(before, glyph, -offset);
        return true;
    }

    private void AttachVerticalCursive(ShapedGlyph child, ShapedGlyph parent, float offset)
    {
        verticalCursiveParents ??= [];
        child.AttachedTo = null;
        // Keep the existing chain joined when a later lookup moves its root.
        if (verticalCursiveParents.Remove(child, out var prior) && prior != parent)
        {
            var reversed = new Stack<(ShapedGlyph Child, ShapedGlyph Parent, float Offset)>();
            var current = child;
            do
            {
                SpendCursiveOperation();
                reversed.Push((prior, current, current.VerticalOriginX - current.X));
                current = prior;
            } while (verticalCursiveParents.Remove(current, out prior) && prior != parent && prior != child);
            while (reversed.TryPop(out var edge))
            {
                verticalCursiveParents[edge.Child] = edge.Parent;
                edge.Child.X = edge.Child.VerticalOriginX + edge.Offset;
            }
        }
        verticalCursiveParents[child] = parent;
        child.X = child.VerticalOriginX + offset;
        if (verticalCursiveParents.GetValueOrDefault(parent) == child)
        {
            verticalCursiveParents.Remove(parent);
            parent.X = parent.VerticalOriginX;
        }
    }

    private float VerticalCursiveParentOffset(ShapedGlyph glyph)
    {
        float offset = 0;
        if (verticalCursiveParents == null) return offset;
        for (int links = 1; links < glyphs.Count && verticalCursiveParents.TryGetValue(glyph, out var parent); links++)
        {
            SpendCursiveOperation();
            offset += parent.X - parent.VerticalOriginX;
            glyph = parent;
        }
        return offset;
    }

    private void FinishVerticalCursive()
    {
        if (verticalCursiveParents == null) return;
        var chain = new Stack<ShapedGlyph>();
        foreach (var glyph in glyphs)
        {
            var root = glyph;
            // Removing each traversed link resolves a chain once and bounds cycles.
            while (verticalCursiveParents.Remove(root, out var parent))
            {
                chain.Push(root);
                root = parent;
            }
            float offset = root.X - root.VerticalOriginX + root.VerticalCursiveOffset;
            while (chain.TryPop(out var child))
            {
                child.VerticalCursiveOffset = offset;
                offset += child.X - child.VerticalOriginX;
            }
        }
    }

    private void SpendCursiveOperation()
    {
        if (--remaining < 0) throw new InvalidDataException("OpenType lookup expansion or recursion limit exceeded.");
    }
}
