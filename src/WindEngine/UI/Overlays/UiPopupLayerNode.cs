using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;

namespace WindEngine.UI.Overlays;

/// <summary>Place this full-size layer above a page's content to host anchored menus.</summary>
public sealed class UiPopupLayerNode : UiModalLayerNode
{
    private UiInputRouter router;
    private UiNode anchor;
    private UiSize requested;
    private UiPoint? at;
    private int revision;
    private UiNode tipOwner;
    private UiToolTipNode tip;
    private UiRect tipAnchorBounds, tipLayerBounds;
    public UiToolTipNode? VisibleToolTip => tip;

    internal static UiPopupLayerNode Find(UiInputRouter input, UiNode owner)
    {
        for (var parent = owner; parent != null; parent = parent.Parent)
            foreach (var child in parent.Children)
                if (child is UiPopupLayerNode layer && layer.Visible && layer.Enabled) return layer;
        return null;
    }

    internal void DisplayTip(UiNode owner, UiToolTipNode next)
    {
        if (HasModal || next == null || next.Parent != null && next != tip) return;
        var box = owner.GetAbsoluteBounds();
        var viewport = GetAbsoluteBounds();
        if (tip == next && tipOwner == owner && !tip.IsMeasureDirty && box == tipAnchorBounds && viewport == tipLayerBounds) return;
        if (tip != next) { HideTip(); tip = Add(next); }
        tipAnchorBounds = box;
        tipLayerBounds = viewport;
        tipOwner = owner;
        ArrangeChildren();
    }

    internal void HideTip()
    {
        if (tip != null) RemoveChild(tip);
        tip = null;
        tipOwner = null;
    }

    public UiPopupLayerNode()
    {
        DrawScrim = false;
        DismissOnOutsidePointer = true;
        ZIndex = int.MaxValue;
        ModalPopped += (_, _) => { anchor = null; router = null; };
    }

    public void Show(UiInputRouter input, UiNode owner, UiNode content, UiSize size, UiPoint? screenPoint = null)
    {
        BclCompat.ThrowIfNull(input);
        BclCompat.ThrowIfNull(owner);
        BclCompat.ThrowIfNull(content);
        if (!input.RootNode.ContainsNode(this) || !input.RootNode.ContainsNode(owner) || ContainsNode(owner))
            throw new ArgumentException("The anchor and popup layer must belong to the same page.");
        if (!float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width <= 0 || size.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(size));
        Close();
        HideTip();
        router = input;
        anchor = owner;
        revision = owner.InteractionRevision;
        requested = size;
        at = screenPoint;
        content.Navigation.IsFocusScope = content.Navigation.TrapFocus = true;
        PushModal(input, content);
        ArrangeChildren();
    }

    public bool Close() => HasModal && PopTopModal(router);

    internal void UpdatePlacement()
    {
        if (anchor == null) return;
        if (anchor.InteractionRevision != revision || !router.RootNode.ContainsNode(anchor)) { Close(); return; }
        for (var n = anchor; n != null; n = n.Parent)
            if (!n.Enabled || !n.Visible) { Close(); return; }
        ArrangeChildren();
    }

    protected override void MeasureChildren(UiSize availableSize)
    {
        // Only the anchored popup and tooltip need to wait for final placement.
        foreach (var child in Tree)
            if (child != tip && (anchor == null || child != TopModal)) child.Measure(availableSize);
    }

    protected override void ArrangeChildren()
    {
        if (tip != null)
        {
            float limit = Math.Min(Bounds.Width, tip.Layout.MaxWidth ?? Bounds.Width);
            tip.Measure(new(limit, Bounds.Height));
            Place(tipOwner, tip, new(Math.Min(limit, tip.DesiredSize.Width), tip.DesiredSize.Height), null);
        }
        if (anchor != null && TopModal != null) Place(anchor, TopModal, requested, at);
    }

    private void Place(UiNode owner, UiNode content, UiSize requested, UiPoint? at)
    {
        var box = owner.GetAbsoluteBounds();
        var start = AbsoluteToLocal(at ?? new UiPoint(box.Left, box.Top));
        var end = AbsoluteToLocal(at ?? new UiPoint(box.Right, box.Bottom));
        float below = Math.Clamp(Bounds.Height - end.Y, 0, Bounds.Height);
        float above = Math.Clamp(start.Y, 0, Bounds.Height);
        bool flip = requested.Height > below && above > below;
        float height = Math.Min(requested.Height, flip ? above : below);
        float width = Math.Min(Bounds.Width, requested.Width);
        UiRect rect = new(Math.Clamp(start.X, 0, Bounds.Width - width),
            Math.Clamp(flip ? start.Y - height : end.Y, 0, Bounds.Height - height), width, height);
        // Tooltip and modal share the same viewport constraints.
        if (content.Bounds == rect && !content.IsMeasureDirty && !content.IsArrangeDirty) return;
        content.Measure(new(width, height));
        content.Arrange(rect);
    }
}
