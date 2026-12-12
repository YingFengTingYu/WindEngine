using WindEngine.Input;
using WindEngine.UI.Containers;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Core;

// The registration is the handle itself. Reusing a node never reactivates an old handle.
internal sealed class UiScreenStack
{
    private readonly UiPanelNode layer = new()
    {
        DebugName = "UiScreenLayer",
        Layout = UiLayoutSpec.Fill(),
        HitTestMode = UiHitTestMode.ChildrenOnly
    };
    private readonly List<UiScreenNodeHandle> pages = [];
    private readonly UiPointerRouter pointers;
    internal UiRoot Root { get; }
    internal UiRootFocus Focus { get; }

    internal UiScreenStack(UiRootFocus focus, UiPointerRouter pointers)
    {
        Focus = focus;
        this.pointers = pointers;
        Root = new(layer) { DrawWithManager = true, UpdateWithManager = true };
        Root.InputRouter.PageProvider = CurrentPage;
    }

    private UiNode CurrentPage()
    {
        if (Focused is { } page) return page.RootNode;
        // Applications can attach controls directly to ScreenRoot alongside registered pages.
        // An empty screen layer must not become the fallback root for keyboard navigation.
        return layer.Children.Count > pages.Count ? layer : null;
    }

    internal UiScreenNodeHandle Focused
    {
        get
        {
            var node = Root.InputRouter.FocusedNode;
            UiScreenNodeHandle top = null;
            for (int i = pages.Count - 1; i >= 0; i--)
            {
                var page = pages[i];
                if (!page.IsActive) continue;
                top ??= page;
                if (node == null || page.RootNode.ContainsNode(node)) return page;
            }
            return node != null && layer.ContainsNode(node) ? null : top;
        }
    }

    internal UiScreenNodeHandle Add(UiNode node, Action updating, Action<Rect> viewportChanged,
        Action<KeyCode> keyDown, Action<TextCharacter> keyChar, Func<bool> visible, Func<bool> disabled, Func<bool> mouse)
    {
        ArgumentNullException.ThrowIfNull(node);
        pages.Find(page => page.RootNode == node)?.Dispose();
        if (pages.Exists(page => page.RootNode == node))
            throw new InvalidOperationException("The screen was registered again during removal.");
        layer.AddChild(node);
        var handle = new UiScreenNodeHandle(this, node, updating, viewportChanged, keyDown, keyChar, visible, disabled, mouse);
        pages.Add(handle);
        try
        {
            handle.Refresh(Root.WidgetBounds);
            UpdateBlocking();
            return handle;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, handle.Dispose);
        }
    }

    internal void Update()
    {
        // A visibility, viewport or update callback may replace any page, including itself.
        var snapshot = pages.ToArray();
        foreach (var page in snapshot) page.Refresh(Root.WidgetBounds);
        UpdateBlocking();
        foreach (var page in snapshot)
            if (page.IsActive) page.Updating?.Invoke();
    }

    private void UpdateBlocking() => Root.BlocksPointerInput =
        pages.Exists(static page => page.IsActive && page.RootNode.HitTestVisible);

    internal void BringToFront(UiScreenNodeHandle handle)
    {
        if (!pages.Remove(handle)) return;
        pages.Add(handle);
        layer.SetChildIndex(handle.RootNode, layer.Children.Count - 1);
    }

    internal void Remove(UiScreenNodeHandle handle)
    {
        if (!pages.Remove(handle)) return;
        var node = handle.RootNode;
        bool focused = node.ContainsNode(Root.InputRouter.FocusedNode);
        layer.RemoveChild(node);
        UpdateBlocking();
        if (focused || layer.Children.Count == 0)
        {
            pointers.Detach(Root);
            Root.CancelKeyRepeat();
            Root.InputRouter.CancelInput();
        }
        if (layer.Children.Count == 0 && Focus.Selected == Root) Focus.Select(null);
    }

    internal void Clear()
    {
        DisposalBatch cleanup = new();
        foreach (var page in pages.ToArray()) cleanup.Dispose(page);
        cleanup.ThrowIfFailed();
    }
}
