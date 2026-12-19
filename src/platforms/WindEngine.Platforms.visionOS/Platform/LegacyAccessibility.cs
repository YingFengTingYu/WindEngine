using CoreGraphics;
using Foundation;
using UIKit;
using WindEngine.App;

namespace WindEngine.Platforms.visionOS.Platform;

internal sealed class LegacyAccessibility(Application app, UIView view) : IDisposable
{
    private readonly UiAccessibilityHost host = new(app);
    private Dictionary<int, WindElement> elements = [];
    private WindElement[] order = [];

    internal void Update(int width, int height, bool active)
    {
        if (!host.Update(width, height, true, active)) return;
        var tree = host.Snapshot;
        var bounds = view.Bounds;
        Dictionary<int, WindElement> next = [];
        List<WindElement> ordered = [];
        Visit(AccessibilityTree.RootId);
        view.IsAccessibilityElement = false;
        if (!ordered.SequenceEqual(order))
        {
            order = ordered.ToArray();
            view.AccessibilityElements = order;
            if (UIAccessibility.IsVoiceOverRunning)
                UIAccessibility.PostNotification(UIAccessibility.LayoutChangedNotification);
        }
        foreach (var element in elements.Values) element.Detach();
        elements = next;

        void Visit(int id)
        {
            var node = tree.Nodes[id];
            if (id != AccessibilityTree.RootId && (node.Info.Role != AccessibilityRole.None ||
                !string.IsNullOrWhiteSpace(node.Info.Name) || node.Actions.HasFlag(AccessibilityAction.Invoke)))
            {
                if (!elements.Remove(id, out var element)) element = new WindElement(view, host, id);
                Rect rect = node.VisibleBounds.IsEmpty() ? node.Bounds : node.VisibleBounds;
                element.Update(node, new CGRect((double)bounds.X + rect.X * (double)bounds.Width / width,
                    (double)bounds.Y + rect.Y * (double)bounds.Height / height,
                    rect.Width * (double)bounds.Width / width, rect.Height * (double)bounds.Height / height));
                next.Add(id, element);
                ordered.Add(element);
            }
            foreach (int child in node.Children) Visit(child);
        }
    }

    public void Dispose()
    {
        view.AccessibilityElements = null;
        foreach (var element in elements.Values) element.Detach();
        order = [];
        elements.Clear();
        host.Dispose();
    }
}

[Register("WindElement")]
public sealed class WindElement : UIAccessibilityElement
{
    private readonly int id;
    private readonly UIView view;
    private UiAccessibilityHost? host;
    private AccessibilityAction actions;
    private AccessibilityRange? range;

    internal WindElement(UIView view, UiAccessibilityHost host, int id) : base(view)
    {
        this.id = id;
        this.host = host;
        this.view = view;
    }

    internal void Update(AccessibilityNode node, CGRect bounds)
    {
        actions = node.Actions;
        range = node.Range;
        AccessibilityLabel = node.Info.Name;
        AccessibilityHint = node.Info.Description;
        AccessibilityValue = node.Info.Password ? null : node.Info.Value;
        ulong traits = node.Info.Role switch
        {
            AccessibilityRole.Button or AccessibilityRole.Toggle => UIAccessibility.TraitButton,
            AccessibilityRole.Link => UIAccessibility.TraitLink,
            AccessibilityRole.Text => UIAccessibility.TraitStaticText,
            AccessibilityRole.Slider => UIAccessibility.TraitAdjustable,
            _ => 0
        };
        if (!node.Enabled) traits |= UIAccessibility.TraitNotEnabled;
        if (node.Info.Checked == true) traits |= UIAccessibility.TraitSelected;
        AccessibilityTraits = traits;
        AccessibilityFrameInContainerSpace = bounds;
    }

    internal void Detach() => host = null;

    public override bool AccessibilityActivate() =>
        host?.Post(id, actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle :
            actions.HasFlag(AccessibilityAction.Invoke) ? AccessibilityAction.Invoke : AccessibilityAction.Focus) == true;

    public override void AccessibilityIncrement() => Adjust(1);
    public override void AccessibilityDecrement() => Adjust(-1);
    private void Adjust(int direction)
    {
        if (range is not { ReadOnly: false } r || !double.IsFinite(r.Value) || !double.IsFinite(r.Minimum) ||
            !double.IsFinite(r.Maximum) || r.Minimum > r.Maximum) return;
        double step = double.IsFinite(r.Step) && r.Step > 0 ? r.Step : (r.Maximum - r.Minimum) / 10;
        host?.Post(id, AccessibilityAction.SetRangeValue, Math.Clamp(r.Value + direction * step, r.Minimum, r.Maximum));
    }

    public override void AccessibilityElementDidBecomeFocused()
    {
        if (host != null && !AccessibilityFrameInContainerSpace.IntersectsWith(view.Bounds))
            host.Post(id, AccessibilityAction.ScrollIntoView);
    }
}
