using WindEngine.Assets.Catalog;
using System.Text.Json;
using WindEngine.ResourcePacks;
using WindEngine.Resources;

namespace WindEngine.Build
{
    internal static class ProfileBuilder
    {
        internal static GameProfile Create(JsonElement manifest, AssetBundleBuilder bundle)
        {
            if (!manifest.TryGetProperty("userPacks", out var opts))
            {
                return null;
            }

            string[] Strings(string key) => opts.TryGetProperty(key, out var array)
                        ? array.EnumerateArray().Select(p => p.GetString()).ToArray() : [];
            var groups = Strings("groups").ToHashSet(StringComparer.Ordinal);
            var decisions = new Dictionary<string, bool>(StringComparer.Ordinal);
            void Inspect(JsonElement item)
            {
                if (item.TryGetProperty("overridable", out var flag))
                {
                    decisions[item.GetProperty("id").GetString()] = flag.GetBoolean();
                }
            }
            foreach (var item in manifest.GetProperty("resources").EnumerateArray())
            {
                Inspect(item);
            }

            if (manifest.TryGetProperty("atlases", out var atlases))
            {
                foreach (var atlas in atlases.EnumerateArray())
                {
                    foreach (var sprite in atlas.GetProperty("images").EnumerateArray())
                    {
                        Inspect(sprite);
                    }
                }
            }

            string package = manifest.GetProperty("package").GetString();
            List<PublicAsset> assets = [];
            var pages = bundle.Records.SelectMany(r => r.Variants).Select(r => r.Properties?.GetValueOrDefault("atlas")).Where(p => p != null).ToHashSet();
            foreach (var tiled in bundle.Records.Where(r => r.Type == "wind.tiled-image"))
                pages.UnionWith(tiled.Variants.SelectMany(v => v.Dependencies));
            foreach (var r in bundle.Records)
            {
                if (pages.Contains(r.Id) || !decisions.GetValueOrDefault(r.Id, groups.Contains(r.Group)))
                {
                    continue;
                }

                VariantLayout ReadLayout(WindEngine.Assets.Catalog.AssetVariant source)
                {
                    var props = source.Properties;
                    int? Size(string logical, string dimension, string padded, int? fallback) =>
                        int.TryParse(props?.GetValueOrDefault(logical) ?? props?.GetValueOrDefault(dimension) ??
                            props?.GetValueOrDefault(padded), out int n) ? n : fallback;
                    var level = source.Texture?.Mips[0];
                    var layout = ImageLayout.Read(r.Id, r.Type == "wind.image" ? props : null);
                    return new(source.Variant,
                        Size("logicalWidth", "width", "contentWidth", level?.Width),
                        Size("logicalHeight", "height", "contentHeight", level?.Height),
                        layout.Cols == 1 ? null : layout.Cols, layout.Rows == 1 ? null : layout.Rows,
                        layout.OffsetX == 0 ? null : layout.OffsetX, layout.OffsetY == 0 ? null : layout.OffsetY,
                        layout.AnimInfo);
                }

                var variants = r.Variants.Select(v => v.Variant).ToArray();
                var standard = ReadLayout(r.Variants.FirstOrDefault(v => v.Variant == ResourceVariant.Default) ?? r.Variants[0]);
                var layouts = r.Type != "wind.image" ? [] : r.Variants.Select(ReadLayout)
                    .Where(v => (v with { Variant = standard.Variant }) != standard).ToArray();
                assets.Add(new PublicAsset(package + ":" + r.Id, r.Type, r.Version,
                    standard.Width, standard.Height, r.Group, standard.Cols, standard.Rows, standard.OffsetX, standard.OffsetY)
                {
                    AnimInfo = standard.AnimInfo,
                    Variants = variants.Length == 1 && variants[0] == ResourceVariant.Default ? null : variants,
                    Layouts = layouts.Length == 0 ? null : layouts
                });
            }
            var result = new GameProfile(opts.GetProperty("gameId").GetString(), opts.GetProperty("resourceApiVersion").GetInt32(), assets.ToArray())
            {
                Name = opts.TryGetProperty("name", out var name) ? name.GetString() : null,
                AdditionalTypes = Strings("additionalTypes"),
                AllowedProperties = opts.TryGetProperty("allowedProperties", out var allowed)
                    ? allowed.Deserialize<Dictionary<string, string[]>>() : null
            };
            return GameProfile.Parse(result.ToJson());
        }
    }
}
