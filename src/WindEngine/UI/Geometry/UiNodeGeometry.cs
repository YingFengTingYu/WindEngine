using WindEngine.UI.Core;

namespace WindEngine.UI.Geometry;

/// <summary>Root-space geometry is independent of the host origin and keyboard pan.</summary>
internal struct UiNodeGeometry
{
    private bool valid;
    internal UiTransform Transform { get; private set; }
    internal UiRect Bounds { get; private set; }

    internal void Resolve(UiNode node)
    {
        if (valid) return;
        var parent = node.Parent?.GetAbsoluteTransform() ?? UiTransform.Identity;
        Transform = parent.Translate(node.ParentOffset).Append(node.Bounds, node.ScaleX, node.ScaleY, node.ScalePivot);
        Bounds = Transform.TransformRect(new(0, 0, node.Bounds.Width, node.Bounds.Height));
        valid = true;
    }

    // A resolved descendant always has a resolved parent. Stop before visiting cold branches.
    internal bool Reset()
    {
        if (!valid) return false;
        valid = false;
        return true;
    }
}
