namespace WindEngine.Resources;

internal static class ResourceDependencyResolver
{
    internal static ResourceEntry[] GetOrder(IReadOnlyDictionary<ResourceId, ResourceEntry> entries,
        ResourceEntry root, bool wholeGroup)
    {
        List<ResourceEntry> order = [];
        HashSet<ResourceId> visited = [], active = [];
        void Visit(ResourceEntry entry)
        {
            var id = entry.Descriptor.Id;
            if (visited.Contains(id)) return;
            if (!active.Add(id)) throw new InvalidDataException($"Cyclic preload dependency at {id}.");
            if (entry.Package is Assets.AssetPackage package)
                foreach (string address in package.Dependencies(id.Name))
                    Visit(entries[ResourceId.Resolve(id.Package, address)]);
            active.Remove(id);
            visited.Add(id);
            order.Add(entry);
        }
        if (wholeGroup)
        {
            string group = root.Descriptor.Group;
            var descriptors = root.Package is Assets.AssetPackage assets
                ? assets.Group(group)
                : root.Package.Descriptors.Where(descriptor => descriptor.Group == group);
            foreach (var descriptor in descriptors) Visit(entries[descriptor.Id]);
        }
        else Visit(root);
        return order.ToArray();
    }
}
