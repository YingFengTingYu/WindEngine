using System.Runtime.CompilerServices;

namespace WindEngine.Audio.Interactive;

/// <summary>Shared reservation budget for sound graphs posted on the same audio service.</summary>
public sealed class AudioVoiceBudget
{
    private static readonly ConditionalWeakTable<AudioService, AudioVoiceBudget> pools = new();
    internal static AudioVoiceBudget For(AudioService service) => pools.GetValue(service, static _ => new());
    internal readonly List<PlayingEvent> Active = [];
    private readonly HashSet<AudioEventPlayer> owners = [];
    private readonly List<IReadOnlyDictionary<uint, int>> policies = [];
    private readonly Dictionary<uint, int> limits = [];
    internal IReadOnlyDictionary<uint, int> BusLimits => limits;

    // Each attached player contributes its bank's limits until it releases the bank.
    // The most restrictive declaration wins for buses shared by several banks.
    internal void Attach(IReadOnlyDictionary<uint, int> policy)
    {
        if (policy.Count == 0) return;
        policies.Add(policy);
        MergeLimits(policy);
    }

    internal void Detach(IReadOnlyDictionary<uint, int> policy)
    {
        if (policy.Count == 0 || !policies.Remove(policy)) return;
        limits.Clear();
        foreach (var remaining in policies) MergeLimits(remaining);
    }

    private void MergeLimits(IReadOnlyDictionary<uint, int> policy)
    {
        foreach (var (bus, cap) in policy)
            limits[bus] = Math.Min(limits.GetValueOrDefault(bus, int.MaxValue), cap);
    }
    internal AudioVoiceBudget() { }
    private int limit = 64;
    public int Limit
    {
        get => limit;
        set => limit = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    public long Reserved { get; private set; }

    internal void Add(PlayingEvent item)
    {
        Active.Add(item);
        Reserved += item.Cost.Total;
    }

    internal void Remove(PlayingEvent item)
    {
        if (Active.Remove(item)) Reserved -= item.Cost.Total;
    }

    internal void Collect()
    {
        foreach (var item in Active) owners.Add(item.Owner);
        try { foreach (var owner in owners) owner.CollectEvents(); }
        finally { owners.Clear(); }
    }
}

internal sealed class VoiceCost
{
    internal int Total;
    internal readonly Dictionary<uint, int> Buses = [];
    internal int On(uint bus) => Buses.GetValueOrDefault(bus);
    internal static int Add(int a, int b) => (int)Math.Min((long)a + b, int.MaxValue);
    internal void Merge(VoiceCost other)
    {
        Total = Add(Total, other.Total);
        foreach (var pair in other.Buses) Buses[pair.Key] = Add(On(pair.Key), pair.Value);
    }
}

public sealed partial class AudioEventPlayer
{
    private AudioVoiceBudget? voicePool;
    private readonly Dictionary<uint, VoiceCost> eventCosts = [];
    private readonly Dictionary<uint, int> nodeCosts = [];
    private int objectVoiceLimit = int.MaxValue;
    public AudioVoiceBudget VoiceBudget
    {
        get
        {
            if (voicePool != null) return voicePool;
            voicePool = service != null ? AudioVoiceBudget.For(service) : new();
            voicePool.Attach(catalog.BusLimits);
            return voicePool;
        }
    }
    public int ObjectVoiceLimit
    {
        get => objectVoiceLimit;
        set => objectVoiceLimit = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    // Reserve all layers before starting a post. A branch takes the peak of its
    // alternatives. Continuous crossfades can have both sides active at once.
    private int NodeCost(uint id)
    {
        if (nodeCosts.TryGetValue(id, out int count)) return count;
        var node = catalog.Nodes[id];
        int Layers(uint[] ids) => ids.Aggregate(0, (n, child) => VoiceCost.Add(n, NodeCost(child)));
        count = node.Kind switch
        {
            "sound" => 1,
            "layer" => Layers(node.Children),
            "switch" => node.Cases.Select(item => Layers(item.Children)).DefaultIfEmpty().Max(),
            "sequence" or "random" => node.Items.Select(item => NodeCost(item.Id)).DefaultIfEmpty().Max(),
            _ => 0
        };
        if (node.Continuous && (node.TransitionMode is 1 or 2 || node.SwitchTransitions.Length > 0))
            count = VoiceCost.Add(count, count);
        return nodeCosts[id] = count;
    }

    private VoiceCost CostOf(uint id)
    {
        if (eventCosts.TryGetValue(id, out var result)) return result;
        result = new();
        foreach (var action in catalog.Events[id])
        {
            if (action.Kind == "event") result.Merge(CostOf(action.Target));
            if (action.Kind != "play") continue;
            int count = NodeCost(action.Target);
            result.Total = VoiceCost.Add(result.Total, count);
            uint bus = catalog.Nodes[action.Target].OutputBus;
            if (bus == 0) bus = catalog.Policies.GetValueOrDefault(id)?.Bus ?? 0;
            for (; bus != 0; bus = catalog.BusParents.GetValueOrDefault(bus))
                result.Buses[bus] = VoiceCost.Add(result.On(bus), count);
        }
        return eventCosts[id] = result;
    }

    private bool Reserve(PlayingEvent item, PlayingEvent? replace)
    {
        var pool = VoiceBudget;
        var cost = item.Cost;
        if (cost.Total > pool.Limit || cost.Total > ObjectVoiceLimit) return false;
        if (replace == null && cost.Total + pool.Reserved <= pool.Limit &&
            ObjectVoiceLimit == int.MaxValue && pool.BusLimits.Count == 0)
        {
            pool.Add(item);
            return true;
        }
        if (pool.Reserved + cost.Total > pool.Limit || pool.BusLimits.Count > 0)
            pool.Collect();
        List<PlayingEvent>? victims = null;
        if (replace != null && !replace.Finished) victims = [replace];
        bool Fit(int limit, int demand, uint bus = 0, AudioObjectPlayback? scope = null)
        {
            if (demand == 0 || limit == int.MaxValue) return true;
            if (demand > limit) return false;
            long used = demand;
            int Weight(PlayingEvent e) => scope != null && e.Scope != scope ? 0 :
                bus == 0 ? e.Cost.Total : e.Cost.On(bus);
            foreach (var e in pool.Active)
                if (victims?.Contains(e) != true) used += Weight(e);
            while (used > limit)
            {
                PlayingEvent? lowest = null;
                foreach (var e in pool.Active)
                {
                    if (Weight(e) == 0 || victims?.Contains(e) == true || e.Policy.Priority > item.Policy.Priority) continue;
                    if (lowest == null || lowest.Policy.Priority > e.Policy.Priority) lowest = e;
                }
                if (lowest == null) return false;
                (victims ??= []).Add(lowest);
                used -= Weight(lowest);
            }
            return true;
        }

        if (!Fit(ObjectVoiceLimit, cost.Total, scope: item.Scope)) return false;
        foreach (var (bus, count) in cost.Buses)
            if (pool.BusLimits.TryGetValue(bus, out int cap) && !Fit(cap, count, bus)) return false;
        if (!Fit(pool.Limit, cost.Total)) return false;
        if (victims != null)
            foreach (var v in victims)
            {
                v.Owner.Stop(v, 0, true);
                v.Owner.stolen++;
            }
        pool.Add(item);
        return true;
    }
}
