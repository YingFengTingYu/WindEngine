namespace WindEngine;

[Flags]
internal enum AccessibilityAction
{
    None = 0,
    Focus = 1,
    Invoke = 2,
    Toggle = 4,
    SetRangeValue = 8,
    SetText = 16,
    ScrollIntoView = 32
}

internal enum AccessibilityActionResult { Applied, Unavailable, Disabled, Unsupported, InvalidArgument }

internal readonly record struct AccessibilityRange(double Value, double Minimum, double Maximum, double Step, bool ReadOnly);

internal sealed record AccessibilityNode(
    int Id, int Parent, int[] Children, AccessibilityInfo Info, Rect Bounds, Rect VisibleBounds,
    bool Enabled, bool Focusable, AccessibilityAction Actions, AccessibilityRange? Range, int Caret = -1);

internal sealed record AccessibilityTree(IReadOnlyDictionary<int, AccessibilityNode> Nodes, int Focus)
{
    internal const int RootId = 1;

    internal static AccessibilityNode CreateRoot(Rect client, Rect visibleBounds, int[] children) =>
        new(RootId, 0, children, default, client, visibleBounds, true, true, AccessibilityAction.Focus, null);

    internal int HitTest(double x, double y)
    {
        return Find(Nodes[RootId]);

        int Find(AccessibilityNode node)
        {
            for (int index = node.Children.Length - 1; index >= 0; index--)
            {
                int child = Find(Nodes[node.Children[index]]);
                if (child != 0) return child;
            }
            Rect bounds = node.VisibleBounds;
            return x >= bounds.X && x < (double)bounds.X + bounds.Width &&
                y >= bounds.Y && y < (double)bounds.Y + bounds.Height ? node.Id : 0;
        }
    }
}
