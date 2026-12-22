namespace WindEngine.Resources.Loading;

internal static class ResourceDependencyResolver
{
    internal static ResourceEntry[] GetOrder(ResourceManager manager, IReadOnlyDictionary<ResourceId, ResourceEntry> entries,
        ResourceEntry root, bool wholeGroup)
    {
        List<ResourceEntry> order = [];
        HashSet<ResourceId> visited = [], active = [];
        void Visit(ResourceEntry entry)
        {
            var id = entry.Descriptor.Id;
            if (visited.Contains(id)) return;
            if (!active.Add(id)) throw new InvalidDataException($"Cyclic preload dependency at {id}.");
            var deferred = entry.Descriptor.Properties.TryGetValue("wind.deferredDependencies", out string ids)
                ? new HashSet<string>(ids.Split('\n'), StringComparer.Ordinal) : null;
            foreach (string address in entry.Descriptor.Dependencies)
                if (deferred?.Contains(address) != true)
                    Visit(entries[manager.Dependency(entry.Descriptor, address)]);
            active.Remove(id);
            visited.Add(id);
            order.Add(entry);
        }
        if (wholeGroup)
        {
            string group = root.Descriptor.Group;
            foreach (var descriptor in root.Package.Group(group))
                foreach (var id in manager.GroupIds(descriptor)) Visit(entries[id]);
            Visit(root);
        }
        else Visit(root);
        return order.ToArray();
    }
}
