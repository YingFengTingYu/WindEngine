using WindEngine.App;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using System.Runtime.InteropServices;
using UIKit;

namespace WindEngine.Platforms;

internal sealed partial class AppleAccessibility(Application app, UIView view) : IDisposable
{
    private static readonly NativeHandle SetElements = Selector.GetHandle("setAccessibilityElements:");
    private readonly UiAccessibilityHost host = new(app);
    private readonly Dictionary<int, Element> elements = new();
    private int[] order = [];

    internal void Update(int width, int height, bool active)
    {
        if (!host.Update(width, height, view.Window != null, active)) return;
        AccessibilityTree tree = host.Snapshot;
        List<int> next = new();
        var viewport = tree.Nodes[AccessibilityTree.RootId].Bounds;
        double sx = (double)view.Bounds.Width / Math.Max(1, viewport.Width);
        double sy = (double)view.Bounds.Height / Math.Max(1, viewport.Height);
        Visit(tree.Nodes[AccessibilityTree.RootId]);

        if (next.SequenceEqual(order)) return;
        foreach (int id in order)
        {
            if (next.Contains(id)) continue;
            elements.Remove(id, out Element? removed);
            removed?.Dispose();
        }
        order = next.ToArray();
        view.IsAccessibilityElement = false;
        using var array = NSArray.FromNSObjects(order.Select(id => (NSObject)elements[id]).ToArray());
        SetAccessibilityElements(view.Handle, SetElements, array.Handle);
        if (UIAccessibility.IsVoiceOverRunning)
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, null);

        void Visit(AccessibilityNode node)
        {
            if (node.Id != AccessibilityTree.RootId && (node.Info.Role != AccessibilityRole.None ||
                !string.IsNullOrWhiteSpace(node.Info.Name) || node.Actions.HasFlag(AccessibilityAction.Invoke)))
            {
                if (!elements.TryGetValue(node.Id, out Element? element))
                    elements.Add(node.Id, element = new Element(view, host));
                Rect bounds = node.VisibleBounds.IsEmpty() ? node.Bounds : node.VisibleBounds;
                element.Update(node, new CGRect(view.Bounds.X + bounds.X * sx, view.Bounds.Y + bounds.Y * sy,
                    bounds.Width * sx, bounds.Height * sy));
                next.Add(node.Id);
            }
            foreach (int id in node.Children) Visit(tree.Nodes[id]);
        }
    }

    public void Dispose()
    {
        host.Dispose();
        SetAccessibilityElements(view.Handle, SetElements, IntPtr.Zero);
        foreach (Element element in elements.Values) element.Dispose();
        elements.Clear();
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial void SetAccessibilityElements(nint view, nint selector, nint elements);

    private sealed class Element(UIView container, UiAccessibilityHost host) : UIAccessibilityElement(container)
    {
        private AccessibilityNode? node;

        internal void Update(AccessibilityNode value, CGRect bounds)
        {
            node = value;
            IsAccessibilityElement = true;
            AccessibilityFrameInContainerSpace = bounds;
            AccessibilityLabel = value.Info.Name;
            AccessibilityHint = value.Info.Description;
            AccessibilityValue = value.Info.Password ? null : value.Info.Value;
            var traits = value.Info.Role switch
            {
                AccessibilityRole.Button or AccessibilityRole.Toggle => UIAccessibilityTrait.Button,
                AccessibilityRole.Link => UIAccessibilityTrait.Link,
                AccessibilityRole.Text => UIAccessibilityTrait.StaticText,
                AccessibilityRole.Slider => UIAccessibilityTrait.Adjustable,
                AccessibilityRole.Dialog => UIAccessibilityTrait.Header,
                _ => UIAccessibilityTrait.None
            };
            if (!value.Enabled) traits |= UIAccessibilityTrait.NotEnabled;
            if (value.Info.Checked == true) traits |= UIAccessibilityTrait.Selected;
            AccessibilityTraits = (ulong)traits;
        }

        [Export("accessibilityActivate")]
        public bool Activate()
        {
            if (node is not { } current) return false;
            AccessibilityAction action = current.Actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle :
                current.Actions.HasFlag(AccessibilityAction.Invoke) ? AccessibilityAction.Invoke : AccessibilityAction.Focus;
            return host.Post(current.Id, action);
        }

        [Export("accessibilityIncrement")]
        public void Increment() => Adjust(1);

        [Export("accessibilityDecrement")]
        public void Decrement() => Adjust(-1);

        [Export("accessibilityElementDidBecomeFocused")]
        public void OnAccessibilityFocus()
        {
            if (node is { } current && current.VisibleBounds.IsEmpty())
                host.Post(current.Id, AccessibilityAction.ScrollIntoView);
        }

        private void Adjust(int direction)
        {
            if (node is not { Range: { ReadOnly: false } range } current) return;
            double step = range.Step > 0 ? range.Step : (range.Maximum - range.Minimum) / 10;
            host.Post(current.Id, AccessibilityAction.SetRangeValue,
                Math.Clamp(range.Value + direction * step, range.Minimum, range.Maximum));
        }
    }
}
