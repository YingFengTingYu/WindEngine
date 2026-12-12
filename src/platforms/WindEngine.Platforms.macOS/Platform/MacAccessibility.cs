using WindEngine.App;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;

namespace WindEngine.Platforms.macOS;

internal sealed class MacAccessibility(Application app, MacOSGameView view) : IDisposable
{
    private readonly UiAccessibilityHost host = new(app);
    private readonly Dictionary<int, Element> elements = new();

    internal void Update(int width, int height, bool active)
    {
        if (!host.Update(width, height, view.Window != null, active)) return;
        var snapshot = host.Snapshot;
        var previousFocus = view.AccessibilityTreeFocus;
        var root = snapshot.Nodes[AccessibilityTree.RootId];
        var viewport = root.Bounds;
        double sx = (double)view.Bounds.Width / Math.Max(1, viewport.Width);
        double sy = (double)view.Bounds.Height / Math.Max(1, viewport.Height);
        bool structureChanged = elements.Count != snapshot.Nodes.Count - 1;
        foreach (var node in snapshot.Nodes.Values)
        {
            if (node.Id == AccessibilityTree.RootId || elements.ContainsKey(node.Id)) continue;
            elements.Add(node.Id, new Element(host));
            structureChanged = true;
        }
        foreach (var node in snapshot.Nodes.Values)
        {
            if (node.Id == AccessibilityTree.RootId) continue;
            Element element = elements[node.Id];
            var parent = node.Parent == AccessibilityTree.RootId ? (NSObject)view : elements[node.Parent];
            Rect bounds = node.VisibleBounds.IsEmpty() ? node.Bounds : node.VisibleBounds;
            double y = view.IsFlipped ? bounds.Y * sy : view.Bounds.Height - (bounds.Y + bounds.Height) * sy;
            var local = new CGRect(view.Bounds.X + bounds.X * sx, view.Bounds.Y + y, bounds.Width * sx, bounds.Height * sy);
            var window = view.Window;
            CGRect screen = window == null ? local : window.ConvertRectToScreen(view.ConvertRectToView(local, null));
            structureChanged |= element.Update(node, parent, screen, node.Children.Select(id => (NSObject)elements[id]).ToArray());
        }
        view.AccessibilityChildren = root.Children.Select(id => (NSObject)elements[id]).ToArray();
        view.AccessibilityTreeFocus = elements.GetValueOrDefault(snapshot.Focus);
        foreach (int id in elements.Keys.Where(id => !snapshot.Nodes.ContainsKey(id)).ToArray())
        {
            elements.Remove(id, out Element? removed);
            removed?.Dispose();
        }
        if (structureChanged) NSAccessibility.PostNotification(view, NSAccessibilityElement.LayoutChangedNotification);
        if (view.AccessibilityTreeFocus is { } focus && focus != previousFocus)
            NSAccessibility.PostNotification(focus, NSAccessibilityElement.UIElementFocusedChangedNotification);
    }

    public void Dispose()
    {
        host.Dispose();
        view.AccessibilityTreeFocus = null;
        view.AccessibilityChildren = [];
        foreach (Element element in elements.Values) element.Dispose();
        elements.Clear();
    }

    private sealed class Element(UiAccessibilityHost host) : NSAccessibilityElement
    {
        private AccessibilityNode? node;

        internal bool Update(AccessibilityNode value, NSObject parent, CGRect bounds, NSObject[] children)
        {
            var previous = node;
            node = value;
            AccessibilityElement = true;
            AccessibilityEnabled = value.Enabled;
            AccessibilityParent = parent;
            AccessibilityFrame = bounds;
            AccessibilityChildren = children;
            AccessibilityLabel = value.Info.Name;
            AccessibilityHelp = value.Info.Description;
            AccessibilityRole = value.Info.Role switch
            {
                WindEngine.AccessibilityRole.Button => "AXButton",
                WindEngine.AccessibilityRole.Toggle => "AXCheckBox",
                WindEngine.AccessibilityRole.Slider => "AXSlider",
                WindEngine.AccessibilityRole.Link => "AXLink",
                WindEngine.AccessibilityRole.TextInput => "AXTextField",
                WindEngine.AccessibilityRole.Text => "AXStaticText",
                WindEngine.AccessibilityRole.ProgressBar => "AXProgressIndicator",
                _ => "AXGroup"
            };
            AccessibilitySubrole = value.Info.Password ? "AXSecureTextField" : null;
            using NSObject? display = value.Info.Password ? null :
                value.Range is { } range ? NSNumber.FromDouble(range.Value) :
                value.Info.Checked is bool selected ? NSNumber.FromBoolean(selected) :
                (value.Info.Value ?? (value.Info.Role == WindEngine.AccessibilityRole.Text ? value.Info.Name : null)) is { } text
                    ? new NSString(text) : null;
            base.AccessibilityValue = display;
            if (previous != null && (previous.Info.Value != value.Info.Value || previous.Info.Checked != value.Info.Checked ||
                previous.Range?.Value != value.Range?.Value))
                NSAccessibility.PostNotification(this, ValueChangedNotification);
            return previous == null || previous.Parent != value.Parent || !previous.Children.AsSpan().SequenceEqual(value.Children);
        }

        public override NSObject? AccessibilityValue
        {
            get => base.AccessibilityValue;
            set
            {
                if (node is not { } current) return;
                if (value is NSNumber number) host.Post(current.Id, AccessibilityAction.SetRangeValue, number.DoubleValue);
                else if (value is NSString text) host.Post(current.Id, AccessibilityAction.SetText, text: text.ToString());
            }
        }

        public override bool AccessibilityFocused
        {
            get => node?.Id == host.Snapshot?.Focus;
            set { if (value && node != null) host.Post(node.Id, AccessibilityAction.Focus); }
        }

        public override bool AccessibilityPerformPress() => node is { } current && host.Post(current.Id,
            current.Actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle : AccessibilityAction.Invoke);

        public override bool AccessibilityPerformIncrement() => Adjust(1);
        public override bool AccessibilityPerformDecrement() => Adjust(-1);

        [Export("accessibilityScrollToVisible")]
        public bool ScrollToVisible() => node is { } current && host.Post(current.Id, AccessibilityAction.ScrollIntoView);

        private bool Adjust(int direction)
        {
            if (node is not { Range: { ReadOnly: false } range } current) return false;
            double step = range.Step > 0 ? range.Step : (range.Maximum - range.Minimum) / 10;
            return host.Post(current.Id, AccessibilityAction.SetRangeValue,
                Math.Clamp(range.Value + direction * step, range.Minimum, range.Maximum));
        }
    }
}
