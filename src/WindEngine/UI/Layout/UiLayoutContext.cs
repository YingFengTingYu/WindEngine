using WindEngine.Fonts;
using WindEngine.Text.Unicode;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Layout;

/// <summary>Dependencies shared by an attached tree. A local edit must not rescan every node.</summary>
internal sealed class UiLayoutContext
{
    private sealed class Watch(Font font)
    {
        internal int Version = font.MetricsVersion;
        internal readonly HashSet<UiNode> Nodes = new(BclCompat.ReferenceComparer);
    }

    private readonly Dictionary<Font, Watch> watches = new(BclCompat.ReferenceComparer);
    private readonly Dictionary<UiNode, List<Font>> dependencies = new(BclCompat.ReferenceComparer);
    private readonly Action<Font> collect;
    private UiServices services;
    private DictionaryLineBreaks breaks;
    private string culture;
    private UiRect? safeArea;
    private HashSet<UiNode> positionDependent;

    internal UiLayoutContext() => collect = Collect;

    internal void Validate(UiNode root)
    {
        var next = root.Services;
        var dictionary = next?.DictionaryBreaks;
        if (services != next || culture != next?.Localization.Culture || breaks != dictionary || safeArea != next?.SafeAreaConstraint)
        {
            services = next;
            culture = next?.Localization.Culture;
            breaks = dictionary;
            safeArea = next?.SafeAreaConstraint;
            root.InvalidateSubtree(UiInvalidation.Measure);
        }

        foreach (var (font, watch) in watches)
        {
            int version = font.MetricsVersion;
            if (watch.Version == version) continue;
            watch.Version = version;
            foreach (var node in watch.Nodes) node.InvalidateMeasure();
        }
    }

    internal void Track(UiNode node)
    {
        if (collecting) throw new InvalidOperationException("Font collection cannot start another layout.");
        collecting = true;
        try
        {
            node.CollectLayoutFonts(collect);
            if (dependencies.TryGetValue(node, out var old))
            {
                for (int i = old.Count - 1; i >= 0; i--)
                {
                    if (Reported(old[i])) continue;
                    Remove(node, old[i]);
                    old.RemoveAt(i);
                }
                if (old.Count == 0) dependencies.Remove(node);
            }
            foreach (var font in reported)
            {
                if (!watches.TryGetValue(font, out var watch)) watches.Add(font, watch = new(font));
                if (!watch.Nodes.Add(node)) continue;
                if (!dependencies.TryGetValue(node, out var list)) dependencies.Add(node, list = []);
                list.Add(font);
            }
        }
        finally
        {
            reported.Clear();
            collecting = false;
        }
    }

    private bool collecting;
    private readonly List<Font> reported = [];
    private bool Reported(Font font)
    {
        foreach (var item in reported)
            if (ReferenceEquals(item, font)) return true;
        return false;
    }

    private void Collect(Font font)
    {
        if (font != null) reported.Add(font);
    }

    internal void Forget(UiNode node)
    {
        positionDependent?.Remove(node);
        if (dependencies.Remove(node, out var fonts))
            foreach (var font in fonts) Remove(node, font);
    }

    internal void TrackPosition(UiNode node) => (positionDependent ??= new(BclCompat.ReferenceComparer)).Add(node);

    // Scrolling and keyboard offsets normally only affect rendering. Revisit the
    // paths whose layout also depends on their position in the window.
    internal void OffsetChanged(UiNode subtree)
    {
        if (positionDependent == null) return;
        foreach (var node in positionDependent)
            if (subtree.ContainsNode(node)) node.InvalidateArrange();
    }

    private void Remove(UiNode node, Font font)
    {
        var watch = watches[font];
        watch.Nodes.Remove(node);
        if (watch.Nodes.Count == 0) watches.Remove(font);
    }
}
