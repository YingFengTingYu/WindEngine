using WindEngine.App;

namespace WindEngine.Platforms.iOS.Legacy;

internal sealed unsafe class LegacyAccessibility : IDisposable
{
    [DllImport("__Internal")] static extern CGRect UIAccessibilityConvertFrameToScreenCoordinates(CGRect bounds, nint view);
    [DllImport("__Internal")] static extern byte CGRectIntersectsRect(CGRect a, CGRect b);
    [DllImport("__Internal")] static extern byte UIAccessibilityIsVoiceOverRunning();
    [DllImport("__Internal")] static extern void UIAccessibilityPostNotification(uint notification, nint argument);

    readonly UiAccessibilityHost host;
    static LegacyAccessibility? current;
    static bool registered;
    Dictionary<int, nint> elements = [];
    Dictionary<nint, AccessibilityNode> nodes = [];
    readonly bool available;
    internal LegacyAccessibility(Application app)
    {
        host = new(app);
        available = Responds(ManagedHost.View, "setAccessibilityElements:");
        if (!available) return;
        if (!registered)
        {
            Register("WindAccessibilityElement", "UIAccessibilityElement", [],
                ("accessibilityActivate", (nint)(delegate* unmanaged<nint, nint, byte>)&Activate, IntPtr.Size == 8 ? "B@:" : "c@:"),
                ("accessibilityIncrement", (nint)(delegate* unmanaged<nint, nint, void>)&Adjust, "v@:"),
                ("accessibilityDecrement", (nint)(delegate* unmanaged<nint, nint, void>)&Adjust, "v@:"),
                ("accessibilityElementDidBecomeFocused", (nint)(delegate* unmanaged<nint, nint, void>)&Focus, "v@:"));
            registered = true;
        }
        current = this;
    }
    [UnmanagedCallersOnly]
    static byte Activate(nint self, nint cmd)
    {
        try
        {
            if (current is not { } owner || !owner.nodes.TryGetValue(self, out var node)) return 0;
            var action = node.Actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle :
                node.Actions.HasFlag(AccessibilityAction.Invoke) ? AccessibilityAction.Invoke : AccessibilityAction.Focus;
            return (byte)(owner.host.Post(node.Id, action) ? 1 : 0);
        }
        catch (Exception) { return 0; }
    }
    [UnmanagedCallersOnly]
    static void Adjust(nint self, nint cmd)
    {
        try
        {
            if (current is not { } owner || !owner.nodes.TryGetValue(self, out var node) || node.Range is not { ReadOnly: false } range) return;
            double step = range.Step > 0 && double.IsFinite(range.Step) ? range.Step : (range.Maximum - range.Minimum) / 10;
            var next = range.Value + (cmd == Selector("accessibilityIncrement") ? step : -step);
            owner.host.Post(node.Id, AccessibilityAction.SetRangeValue, Math.Clamp(next, range.Minimum, range.Maximum));
        }
        catch (Exception e) { Console.Error.WriteLine(e); }
    }
    [UnmanagedCallersOnly]
    static void Focus(nint self, nint cmd)
    {
        try
        {
            if (current is not { } owner || !owner.nodes.TryGetValue(self, out var node)) return;
            var view = ManagedHost.View;
            if (CGRectIntersectsRect(NSObject.AccessibilityFrame(self), UIAccessibilityConvertFrameToScreenCoordinates(UIView.Bounds(view), view)) == 0)
                owner.host.Post(node.Id, AccessibilityAction.ScrollIntoView);
        }
        catch (Exception e) { Console.Error.WriteLine(e); }
    }
    static ulong Trait(string name) => *(ulong*)Symbol(name);
    internal void Update(int width, int height, bool active)
    {
        if (!available || width <= 0 || height <= 0 || !host.Update(width, height, true, active)) return;
        using var pool = new AutoreleasePool();
        nint view = ManagedHost.View;
        var bounds = UIView.Bounds(view);
        double sx = (double)bounds.Width / width, sy = (double)bounds.Height / height;
        var tree = host.Snapshot;
        var next = new Dictionary<int, nint>();
        var nextNodes = new Dictionary<nint, AccessibilityNode>();
        nint array = NSObject.Autorelease(New("NSMutableArray"));
        Visit(AccessibilityTree.RootId);
        bool changed = NSArray.IsEqualToArray(NSObject.AccessibilityElements(view), array) == 0;
        nodes = nextNodes;
        elements = next;
        NSObject.SetIsAccessibilityElement(view, 0);
        NSObject.SetAccessibilityElements(view, array);
        if (changed && UIAccessibilityIsVoiceOverRunning() != 0)
            UIAccessibilityPostNotification(*(uint*)Symbol("UIAccessibilityLayoutChangedNotification"), 0);

        void Visit(int id)
        {
            var node = tree.Nodes[id];
            var info = node.Info;
            if (id != AccessibilityTree.RootId && (info.Role != AccessibilityRole.None ||
                !string.IsNullOrWhiteSpace(info.Name) || node.Actions.HasFlag(AccessibilityAction.Invoke)))
            {
                if (!elements.TryGetValue(id, out var el))
                    el = NSObject.Autorelease(UIAccessibilityElement.InitWithAccessibilityContainer(Alloc("WindAccessibilityElement"), view));
                NSObject.SetAccessibilityLabel(el, ObjC.String(info.Name));
                NSObject.SetAccessibilityHint(el, ObjC.String(info.Description));
                NSObject.SetAccessibilityValue(el, ObjC.String(info.Password ? null : info.Value));
                ulong traits = info.Role switch
                {
                    AccessibilityRole.Button or AccessibilityRole.Toggle => Trait("UIAccessibilityTraitButton"),
                    AccessibilityRole.Link => Trait("UIAccessibilityTraitLink"),
                    AccessibilityRole.Text => Trait("UIAccessibilityTraitStaticText"),
                    AccessibilityRole.Slider => Trait("UIAccessibilityTraitAdjustable"),
                    _ => 0
                };
                if (!node.Enabled) traits |= Trait("UIAccessibilityTraitNotEnabled");
                if (info.Checked == true) traits |= Trait("UIAccessibilityTraitSelected");
                NSObject.SetAccessibilityTraits(el, traits);
                var rect = node.VisibleBounds.IsEmpty() ? node.Bounds : node.VisibleBounds;
                CGRect local = new((double)bounds.X + rect.X * sx, (double)bounds.Y + rect.Y * sy, rect.Width * sx, rect.Height * sy);
                NSObject.SetAccessibilityFrame(el, UIAccessibilityConvertFrameToScreenCoordinates(local, view));
                NSMutableArray.AddObject(array, el);
                next[id] = el;
                nextNodes[el] = node;
            }
            foreach (var child in node.Children) Visit(child);
        }
    }
    public void Dispose()
    {
        if (current == this)
        {
            current = null;
            NSObject.SetAccessibilityElements(ManagedHost.View, 0);
        }
        host.Dispose();
    }
}
