using WindEngine.UI.Layout;

namespace WindEngine.UI.Core;

/// <summary>Owns structural order, attachment and the derived paint order of one node.</summary>
internal sealed class UiNodeTree : IReadOnlyList<UiNode>
{
    private readonly UiNode owner;

    internal UiNodeTree(UiNode node) => owner = Root = node;

    private readonly List<UiNode> children = [];
    private UiNode[] paintOrder;
    private int index = -1;
    private int zIndex;

    private UiLayoutContext context;
    internal UiLayoutContext LayoutContext => Root.Tree.context ??= new();
    internal UiNode Parent { get; private set; }
    internal UiNode Root { get; private set; }
    // Pointer, popup, drag and accessibility targets all expire on hide, detach or row reuse.
    internal int InteractionRevision { get; private set; }

    internal int Index => index;
    public int Count => children.Count;
    public UiNode this[int i] => children[i];
    public List<UiNode>.Enumerator GetEnumerator() => children.GetEnumerator();
    IEnumerator<UiNode> IEnumerable<UiNode>.GetEnumerator() => GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    internal int ZIndex
    {
        get => zIndex;
        set
        {
            if (zIndex == value) return;
            zIndex = value;
            if (Parent != null)
            {
                Parent.Tree.paintOrder = null;
                Parent.InvalidateVisual();
            }
        }
    }

    internal UiNode[] PaintOrder
    {
        get
        {
            if (paintOrder != null) return paintOrder;
            paintOrder = children.ToArray();
            for (int i = 1; i < paintOrder.Length; i++)
            {
                if (paintOrder[i - 1].ZIndex <= paintOrder[i].ZIndex) continue;
                Array.Sort(paintOrder, static (a, b) =>
                {
                    int z = a.ZIndex.CompareTo(b.ZIndex);
                    return z != 0 ? z : a.Tree.index.CompareTo(b.Tree.index);
                });
                break;
            }
            return paintOrder;
        }
    }

    internal void Attach(UiNode child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (child.RegisteredRoot != null) throw new InvalidOperationException("Detach a registered root before parenting its tree.");
        if (child.ContainsNode(owner)) throw new InvalidOperationException("A node cannot contain itself.");
        if (child.Parent != null)
        {
            child.Parent.RemoveChild(child);
            // Removal runs user callbacks. Do not steal a node they have already attached.
            if (child.Parent != null || child.RegisteredRoot != null || child.ContainsNode(owner))
                throw new InvalidOperationException("The tree changed while detaching the child.");
        }

        child.Tree.Parent = owner;
        child.Tree.index = Count;
        children.Add(child);
        child.Tree.SetRoot(Root);
        Changed();
    }

    internal bool Detach(UiNode child)
    {
        if (child?.Parent != owner) return false;
        int position = child.Tree.index;
        children.RemoveAt(position);
        Reindex(position, Count);
        child.Tree.Unlink();
        Changed();
        child.OnUnreachable();
        return true;
    }

    internal void Clear()
    {
        if (Count == 0) return;
        var removed = children.ToArray();
        children.Clear();
        foreach (var child in removed) child.Tree.Unlink();
        Changed();
        foreach (var child in removed)
            if (child.Parent == null) child.OnUnreachable();
    }

    private void Unlink()
    {
        Parent = null;
        index = -1;
        SetRoot(owner);
    }

    private void SetRoot(UiNode root)
    {
        Root.Tree.context?.Forget(owner);
        Root = root;
        owner.MarkAttached();
        foreach (var child in children) child.Tree.SetRoot(root);
        if (owner != root) context = null;
    }

    internal bool Move(UiNode child, int target)
    {
        if (child?.Parent != owner) return false;
        int previous = child.Tree.index;
        target = Math.Clamp(target, 0, Count - 1);
        if (previous == target) return true;
        children.RemoveAt(previous);
        children.Insert(target, child);
        Reindex(Math.Min(previous, target), Math.Max(previous, target) + 1);
        Changed();
        return true;
    }

    private void Reindex(int start, int end)
    {
        for (int i = start; i < end; i++) children[i].Tree.index = i;
    }

    private void Changed()
    {
        paintOrder = null;
        owner.InvalidateMeasure();
    }

    internal void NotifyDescendants(bool hidden)
    {
        InteractionRevision = unchecked(InteractionRevision + 1);
        owner.FocusOwner?.SetFocus(null);
        if (hidden) owner.NotifyHidden();
        // A callback can remove a sibling, close an overlay or reparent its own subtree.
        foreach (var child in children.ToArray())
        {
            if (child.Parent != owner) continue;
            if (hidden) child.Tree.NotifyDescendants(true);
            else child.OnUnreachable();
        }
    }
}
