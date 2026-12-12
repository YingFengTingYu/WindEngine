using WindEngine.App;
using WindEngine.UI.Accessibility;

namespace WindEngine;

/// <summary>Keeps platform readers on immutable snapshots and sends their actions to the application loop.</summary>
internal sealed class UiAccessibilityHost(Application app) : IDisposable
{
    private readonly UiAccessibilityTree tree = new();
    private AccessibilityTree snapshot;
    private volatile bool disposed;

    internal AccessibilityTree Snapshot => Volatile.Read(ref snapshot);

    internal bool Update(int width, int height, bool visible, bool focused)
    {
        if (disposed) return false;
        using var scope = app.Loop.Enter();
        var next = tree.Capture(app.UI, new Rect(0, 0, width, height), visible, focused);
        var previous = Snapshot;
        if (previous != null && previous.Focus == next.Focus && previous.Nodes.Count == next.Nodes.Count &&
            next.Nodes.All(pair => previous.Nodes.TryGetValue(pair.Key, out var old) &&
                old == (pair.Value with { Children = old.Children }) && old.Children.AsSpan().SequenceEqual(pair.Value.Children)))
            return false;
        Volatile.Write(ref snapshot, next);
        return true;
    }

    internal bool Post(int id, AccessibilityAction action, double value = 0, string text = null)
    {
        if (disposed || Snapshot?.Nodes.TryGetValue(id, out var node) != true || !node.Enabled ||
            action == AccessibilityAction.None || !node.Actions.HasFlag(action))
            return false;
        if (action == AccessibilityAction.SetRangeValue &&
            (node.Range is not { } range || !double.IsFinite(value) || value < range.Minimum || value > range.Maximum))
            return false;
        return app.Loop.TryPost(() =>
        {
            if (!disposed) tree.Perform(app.UI, id, action, value, text);
        });
    }

    public void Dispose()
    {
        disposed = true;
        Volatile.Write(ref snapshot, null);
        tree.Clear();
    }
}
