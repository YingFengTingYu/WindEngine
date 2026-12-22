using WindEngine.ResourcePacks;

namespace WindEngine.PackStudio;

internal static class StudioAssets
{
    internal static PackAtlas Owner(PackManifest project, string id) =>
        project.Atlases.FirstOrDefault(a => a.Images.Any(i => i.Id == id));

    // Replacing the source keeps the sprite in its original atlas. Removing its last sprite removes the page set.
    internal static PackManifest Change(PackManifest project, string id, PackAsset asset)
    {
        if (id == null) return project with { Resources = [.. project.Resources, asset] };
        var owner = Owner(project, id);
        if (owner == null)
            return project with { Resources = project.Resources.Where(a => a.Id != id || asset != null)
                .Select(a => a.Id == id ? asset : a).ToArray() };

        var images = owner.Images.Where(i => i.Id != id || asset != null)
            .Select(i => i.Id == id ? PackSprite.FromAsset(asset) : i).ToArray();
        return project with { Atlases = project.Atlases.Where(a => a != owner || images.Length > 0)
            .Select(a => a == owner ? a with { Images = images } : a).ToArray() };
    }

    internal static PackManifest SetAtlas(PackManifest project, PackAtlas original, PackAtlas updated)
    {
        var selected = updated.Images.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var resources = project.Resources.Where(r => !selected.Contains(r.Id)).ToList();
        if (original != null)
            resources.AddRange(original.Images.Where(i => !selected.Contains(i.Id)).Select(i => i.ToAsset(original.Group)));
        var atlases = project.Atlases.ToList();
        int index = original == null ? atlases.Count : atlases.IndexOf(original);
        if (original != null) atlases.RemoveAt(index);
        if (updated.Images.Length != 0) atlases.Insert(index, updated);
        return project with { Resources = resources.ToArray(), Atlases = atlases.ToArray() };
    }
}
