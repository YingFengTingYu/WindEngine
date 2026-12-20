using WindEngine.Fonts;
using WindEngine.Input;
using WindEngine.UI.Input;

namespace WindEngine.UI.Core;

public sealed class UiScreenNodeHandle : IDisposable
{
    private UiScreenStack owner;
    private readonly Func<bool> visible, disabled, mouse;
    private readonly Action<Rect> viewportChanged;
    private Rect? viewport;
    internal Action Updating { get; }
    internal Action<KeyCode> KeyDownReceived { get; }
    internal Action<TextCharacter> KeyCharReceived { get; }

    internal UiScreenNodeHandle(UiScreenStack owner, UiNode node, Action updating, Action<Rect> viewportChanged,
        Action<KeyCode> keyDown, Action<TextCharacter> keyChar, Func<bool> visible, Func<bool> disabled, Func<bool> mouse)
    {
        this.owner = owner;
        RootNode = node;
        Updating = updating;
        this.viewportChanged = viewportChanged;
        KeyDownReceived = keyDown;
        KeyCharReceived = keyChar;
        this.visible = visible;
        this.disabled = disabled;
        this.mouse = mouse;
    }

    public UiNode RootNode { get; }
    public UiInputRouter? InputRouter => owner?.Root.InputRouter;
    public bool IsDisposed => owner == null;
    internal bool IsActive => owner != null && RootNode.Visible && RootNode.Enabled && RootNode.Parent == owner.Root.RootNode;

    internal void Refresh(Rect bounds)
    {
        if (IsDisposed) return;
        bool show = visible?.Invoke() ?? true;
        if (IsDisposed) return;
        bool enabled = disabled?.Invoke() != true;
        if (IsDisposed) return;
        bool hit = show && enabled && mouse?.Invoke() != false;
        if (IsDisposed) return;
        RootNode.Visible = show;
        if (IsDisposed) return;
        RootNode.Enabled = enabled;
        RootNode.HitTestVisible = hit;
        if (!IsActive || viewport == bounds) return;
        viewport = bounds;
        viewportChanged?.Invoke(bounds);
    }

    public void BringToFront() => owner?.BringToFront(this);
    public void SetFocused() => owner?.Focus.Select(owner.Root);
    public void ClearFocused()
    {
        if (owner != null && owner.Focus.Selected == owner.Root) owner.Focus.Select(null);
    }

    public void FocusDefault()
    {
        if (!IsActive) return;
        SetFocused();
        if (IsActive && !InputRouter.FocusDefault(RootNode)) InputRouter?.SetFocus(null);
    }

    public void SetDebugDrawEnabled(bool enabled)
    {
        if (owner != null) owner.Root.DebugDrawEnabled = enabled;
    }

    public void SetDebugFont(Font font)
    {
        if (owner != null) owner.Root.DebugFont = font;
    }

    public void Dispose()
    {
        var previous = owner;
        owner = null;
        previous?.Remove(this);
    }
}
