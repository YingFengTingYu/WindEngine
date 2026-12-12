#nullable enable annotations
using global::Android.Content;
using global::Android.OS;
using global::Android.Views;
using global::Android.Views.Accessibility;
using AndroidAction = global::Android.Views.Accessibility.Action;
using NativeAction = global::Android.Views.Accessibility.AccessibilityNodeInfo.AccessibilityAction;
using NativeRect = global::Android.Graphics.Rect;

namespace WindEngine.Platforms.Android.Input;

internal sealed class AndroidAccessibilityProvider(View view, Func<UiAccessibilityHost?> current) : AccessibilityNodeProvider
{
    private readonly AccessibilityManager manager = (AccessibilityManager)view.Context.GetSystemService(Context.AccessibilityService);
    private int accessibilityFocus;
    private int hovered;
    private int changePosted;
    internal bool IsEnabled => manager.IsEnabled;

    internal void NotifyChanged()
    {
        if (!IsEnabled || Interlocked.Exchange(ref changePosted, 1) != 0) return;
        if (!view.Post(() =>
        {
            Interlocked.Exchange(ref changePosted, 0);
            var tree = current()?.Snapshot;
            if (accessibilityFocus != 0 && tree?.Nodes.ContainsKey(accessibilityFocus) != true)
            {
                Send(accessibilityFocus, EventTypes.ViewAccessibilityFocusCleared);
                accessibilityFocus = 0;
            }
            Send(HostViewId, EventTypes.WindowContentChanged);
        })) Interlocked.Exchange(ref changePosted, 0);
    }

    public override AccessibilityNodeInfo? CreateAccessibilityNodeInfo(int virtualViewId)
    {
        var tree = current()?.Snapshot;
#pragma warning disable CA1422 // Obtain still supports the minimum SDK and creates the required virtual source.
        if (virtualViewId == HostViewId)
        {
            var root = AccessibilityNodeInfo.Obtain(view);
            view.OnInitializeAccessibilityNodeInfo(root);
            if (tree != null)
                foreach (int child in tree.Nodes[AccessibilityTree.RootId].Children) root.AddChild(view, child);
            return root;
        }
        if (tree?.Nodes.TryGetValue(virtualViewId, out var node) != true || virtualViewId == AccessibilityTree.RootId)
            return null;
        var info = AccessibilityNodeInfo.Obtain(view, virtualViewId);
#pragma warning restore CA1422
        if (node.Parent == AccessibilityTree.RootId) info.SetParent(view);
        else info.SetParent(view, node.Parent);
        foreach (int child in node.Children) info.AddChild(view, child);
        info.PackageName = view.Context.PackageName;
        info.ClassName = node.Info.Role switch
        {
            AccessibilityRole.Button => "android.widget.Button",
            AccessibilityRole.Toggle => "android.widget.CheckBox",
            AccessibilityRole.TextInput => "android.widget.EditText",
            AccessibilityRole.Slider => "android.widget.SeekBar",
            AccessibilityRole.ProgressBar => "android.widget.ProgressBar",
            AccessibilityRole.Dialog => "android.app.Dialog",
            _ => node.Actions.HasFlag(AccessibilityAction.Invoke) ? "android.widget.Button" : "android.widget.TextView"
        };
        info.Enabled = node.Enabled;
        info.Focusable = node.Focusable;
        info.Focused = tree.Focus == node.Id;
        info.AccessibilityFocused = accessibilityFocus == node.Id;
        info.Checkable = node.Info.Checked.HasValue;
#pragma warning disable CA1422 // The two-state API is used on Android versions before API 36.
        info.Checked = node.Info.Checked == true;
#pragma warning restore CA1422
        info.Password = node.Info.Password;
        info.Editable = node.Actions.HasFlag(AccessibilityAction.SetText);
        info.Clickable = node.Actions.HasFlag(AccessibilityAction.Invoke) || node.Actions.HasFlag(AccessibilityAction.Toggle) ||
            node.Info.Role == AccessibilityRole.TextInput && node.Focusable;
        info.ContentDescription = node.Info.Role == AccessibilityRole.Text ? node.Info.Description : node.Info.Name;
        info.Text = node.Info.Role == AccessibilityRole.Text ? node.Info.Name : node.Info.Value;
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            info.ScreenReaderFocusable = node.Info.Role != AccessibilityRole.None || !string.IsNullOrWhiteSpace(node.Info.Name);
        if (node.Range is { } range)
        {
#pragma warning disable CA1422
            info.SetRangeInfo(AccessibilityNodeInfo.RangeInfo.Obtain(RangeType.Float,
                (float)range.Minimum, (float)range.Maximum, (float)range.Value));
#pragma warning restore CA1422
        }
        var position = new int[2];
        view.GetLocationOnScreen(position);
        Rect viewport = tree.Nodes[AccessibilityTree.RootId].Bounds;
        double sx = (double)view.Width / Math.Max(1, viewport.Width);
        double sy = (double)view.Height / Math.Max(1, viewport.Height);
        Rect bounds = node.VisibleBounds;
        info.VisibleToUser = view.IsShown && !bounds.IsEmpty();
        using var screen = new NativeRect(
            position[0] + (int)Math.Floor(bounds.X * sx), position[1] + (int)Math.Floor(bounds.Y * sy),
            position[0] + (int)Math.Ceiling((bounds.X + bounds.Width) * sx),
            position[1] + (int)Math.Ceiling((bounds.Y + bounds.Height) * sy));
        info.SetBoundsInScreen(screen);
#pragma warning disable CA1422
        Rect parent = tree.Nodes[node.Parent].Bounds;
        using var local = new NativeRect((int)Math.Floor((bounds.X - parent.X) * sx), (int)Math.Floor((bounds.Y - parent.Y) * sy),
            (int)Math.Ceiling((bounds.X + bounds.Width - parent.X) * sx), (int)Math.Ceiling((bounds.Y + bounds.Height - parent.Y) * sy));
        info.SetBoundsInParent(local);
#pragma warning restore CA1422
        info.AddAction(info.AccessibilityFocused ? NativeAction.ActionClearAccessibilityFocus : NativeAction.ActionAccessibilityFocus);
        if (info.Clickable) info.AddAction(NativeAction.ActionClick);
        if (info.Focusable) info.AddAction(NativeAction.ActionFocus);
        if (info.Editable) info.AddAction(NativeAction.ActionSetText);
        if (node.Actions.HasFlag(AccessibilityAction.SetRangeValue))
        {
            info.Scrollable = true;
            info.AddAction(NativeAction.ActionScrollForward);
            info.AddAction(NativeAction.ActionScrollBackward);
            if (OperatingSystem.IsAndroidVersionAtLeast(24)) info.AddAction(NativeAction.ActionSetProgress);
        }
        if (node.Actions.HasFlag(AccessibilityAction.ScrollIntoView)) info.AddAction(NativeAction.ActionShowOnScreen);
        return info;
    }

    public override AccessibilityNodeInfo? FindFocus(NodeFocus focus)
    {
        int id = focus == NodeFocus.Accessibility ? accessibilityFocus : current()?.Snapshot?.Focus ?? 0;
        return id <= AccessibilityTree.RootId ? null : CreateAccessibilityNodeInfo(id);
    }

    public override bool PerformAction(int virtualViewId, AndroidAction action, Bundle? arguments)
    {
        if (virtualViewId == HostViewId) return view.PerformAccessibilityAction(action, arguments);
        var host = current();
        if (host?.Snapshot?.Nodes.TryGetValue(virtualViewId, out var node) != true) return false;
        int code = (int)action;
        if (code == NativeAction.ActionAccessibilityFocus.Id)
        {
            if (accessibilityFocus == virtualViewId || !manager.IsTouchExplorationEnabled) return false;
            if (accessibilityFocus != 0) Send(accessibilityFocus, EventTypes.ViewAccessibilityFocusCleared);
            accessibilityFocus = virtualViewId;
            host.Post(virtualViewId, AccessibilityAction.ScrollIntoView);
            Send(virtualViewId, EventTypes.ViewAccessibilityFocused);
            return true;
        }
        if (code == NativeAction.ActionClearAccessibilityFocus.Id && accessibilityFocus == virtualViewId)
        {
            accessibilityFocus = 0;
            Send(virtualViewId, EventTypes.ViewAccessibilityFocusCleared);
            return true;
        }
        if (code == NativeAction.ActionClick.Id)
            return host.Post(virtualViewId, node.Actions.HasFlag(AccessibilityAction.Toggle) ? AccessibilityAction.Toggle :
                node.Info.Role == AccessibilityRole.TextInput ? AccessibilityAction.Focus : AccessibilityAction.Invoke);
        if (code == NativeAction.ActionFocus.Id) return host.Post(virtualViewId, AccessibilityAction.Focus);
        if (code == NativeAction.ActionSetText.Id && arguments != null)
            return host.Post(virtualViewId, AccessibilityAction.SetText, text: arguments.GetCharSequence("ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE")?.ToString());
        if (OperatingSystem.IsAndroidVersionAtLeast(24) && code == NativeAction.ActionSetProgress.Id && arguments != null)
            return host.Post(virtualViewId, AccessibilityAction.SetRangeValue, arguments.GetFloat("android.view.accessibility.action.ARGUMENT_PROGRESS_VALUE", float.NaN));
        if (node.Range is { ReadOnly: false } range &&
            (code == NativeAction.ActionScrollForward.Id || code == NativeAction.ActionScrollBackward.Id))
        {
            double step = range.Step > 0 ? range.Step : (range.Maximum - range.Minimum) / 10;
            double value = code == NativeAction.ActionScrollForward.Id ? range.Value + step : range.Value - step;
            return host.Post(virtualViewId, AccessibilityAction.SetRangeValue, Math.Clamp(value, range.Minimum, range.Maximum));
        }
        return code == NativeAction.ActionShowOnScreen.Id && host.Post(virtualViewId, AccessibilityAction.ScrollIntoView);
    }

    internal bool HandleHover(MotionEvent e)
    {
        if (!manager.IsTouchExplorationEnabled || current()?.Snapshot is not { } tree) return false;
        if (e.ActionMasked is not (MotionEventActions.HoverEnter or MotionEventActions.HoverMove or MotionEventActions.HoverExit))
            return false;
        Rect viewport = tree.Nodes[AccessibilityTree.RootId].Bounds;
        int target = e.ActionMasked == MotionEventActions.HoverExit ? 0 : tree.HitTest(
            e.GetX() * viewport.Width / Math.Max(1, view.Width), e.GetY() * viewport.Height / Math.Max(1, view.Height));
        if (target == AccessibilityTree.RootId) target = 0;
        if (hovered != target)
        {
            if (target != 0) Send(target, EventTypes.ViewHoverEnter);
            if (hovered != 0) Send(hovered, EventTypes.ViewHoverExit);
            hovered = target;
        }
        return true;
    }

    private void Send(int id, EventTypes type)
    {
        if (!IsEnabled || view.Parent == null) return;
#pragma warning disable CA1422
        var e = AccessibilityEvent.Obtain(type);
#pragma warning restore CA1422
        e.PackageName = view.Context.PackageName;
        e.ClassName = "android.view.View";
        if (id == HostViewId)
        {
            e.SetSource(view);
            e.ContentChangeTypes = ContentChangeTypes.Subtree;
        }
        else e.SetSource(view, id);
        view.Parent.RequestSendAccessibilityEvent(view, e);
    }
}
