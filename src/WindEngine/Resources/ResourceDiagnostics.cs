#nullable enable annotations
namespace WindEngine.Resources;

public enum ResourceDiagnosticsLevel
{
    /// <summary>Keep only operational state such as current leases, reservations and residency.</summary>
    Off,
    /// <summary>Collect counts without timing loads or tracking individual leases.</summary>
    Basic,
    /// <summary>Also time loads, reads and texture uploads, and track outstanding leases.</summary>
    Detailed
}

public enum ResourceLeaseKind { Direct, Dependency, Preload, View }

/// <summary>Owner is the requesting resource for a dependency or the root for a preload.
/// A collected lease that was never disposed is marked abandoned. No asset or lease is retained.</summary>
public readonly record struct ResourceLeaseInfo(ResourceId Id, ResourceLeaseKind Kind, ResourceId? Owner,
    bool IsAbandoned, string? StackTrace);

public sealed partial class ResourceManager
{
    private static ResourceDiagnosticsLevel DefaultDiagnostics()
    {
#if ILBACKPORT
        return ResourceDiagnosticsLevel.Off;
#else
        // Read the host's build configuration, even when the engine itself came from a Release package.
        var setting = AppContext.GetData("WindEngine.ResourceDiagnostics") as string;
        if (string.Equals(setting, "Basic", StringComparison.OrdinalIgnoreCase)) return ResourceDiagnosticsLevel.Basic;
        if (string.Equals(setting, "Detailed", StringComparison.OrdinalIgnoreCase)) return ResourceDiagnosticsLevel.Detailed;
        return ResourceDiagnosticsLevel.Off;
#endif
    }

    /// <summary>Changing levels starts a fresh measurement interval for this manager and its views.
    /// Existing leases remain valid. Only subsequent acquisitions can have source information.</summary>
    public ResourceDiagnosticsLevel DiagnosticsLevel
    {
        get { CheckThread(); return scheduler.Level; }
        set
        {
            CheckThread();
            if ((uint)value > (uint)ResourceDiagnosticsLevel.Detailed)
                throw new ArgumentOutOfRangeException(nameof(value));
            var root = parent ?? this;
            if (root.scheduler.Level == value) return;
            root.ChangeLevel(value);
            foreach (var view in root.views) view.ChangeLevel(value);
        }
    }

    private void ChangeLevel(ResourceDiagnosticsLevel level)
    {
        scheduler.SetLevel(level);
        registrations = null;
        foreach (var preload in preloads) preload.OriginStack = null;
        foreach (var entry in entries.Values)
        {
            entry.Statistics = level == ResourceDiagnosticsLevel.Off || entry.Asset == null && !entry.Loading
                ? null : new ResourceLoadStatistics(level);
            if (entry.SharedSource == null && entry.Asset is Textures.AssetImage page)
                page.Statistics = entry.Statistics;
        }
    }

    /// <summary>Opt into acquisition stacks for new leases in Detailed mode. Stacks may include local paths.</summary>
    public bool TraceLeaseStacks
    {
        get { CheckThread(); return (parent ?? this).traceStacks; }
        set { CheckThread(); (parent ?? this).traceStacks = value; }
    }

    private bool traceStacks;
    private sealed record Registration(WeakReference<object> Handle, ResourceLeaseInfo Info);
    private Dictionary<ResourceId, List<Registration>>? registrations;

    internal string? LeaseStack()
    {
        if (scheduler.Level != ResourceDiagnosticsLevel.Detailed || !(parent ?? this).traceStacks) return null;
#if ILBACKPORT
        return null;
#else
        try { return Environment.StackTrace; }
        catch (NotSupportedException) { return null; }
#endif
    }

    internal void TrackLease(ResourceEntry entry, object handle, ResourceLeaseKind kind,
        ResourceId? owner = null, string? stack = null)
    {
        if (scheduler.Level != ResourceDiagnosticsLevel.Detailed) return;
        var id = entry.Descriptor.Id;
        registrations ??= new();
        if (!registrations.TryGetValue(id, out var list)) registrations.Add(id, list = []);
        list.Add(new(new(handle), new(id, kind, owner, false, stack)));
    }

    internal void ForgetLease(ResourceEntry entry, object handle)
    {
        if (registrations == null) return;
        var id = entry.Descriptor.Id;
        if (!registrations.TryGetValue(id, out var list)) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!list[i].Handle.TryGetTarget(out var target) || !ReferenceEquals(target, handle)) continue;
            list.RemoveAt(i);
            if (list.Count == 0) registrations.Remove(id);
            return;
        }
    }

    /// <summary>Snapshot of still outstanding leases acquired during the current Detailed interval.</summary>
    public ResourceLeaseInfo[] CaptureLeases()
    {
        CheckThread();
        if (registrations == null || registrations.Count == 0) return [];
        var result = new List<ResourceLeaseInfo>();
        foreach (var list in registrations.Values)
            foreach (var item in list)
                result.Add(item.Info with { IsAbandoned = !item.Handle.TryGetTarget(out _) });
        return result.ToArray();
    }
}
