using System.Text.Json;
using WindEngine.ResourcePacks;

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
                    decisions.Add(item.GetProperty("id").GetString(), flag.GetBoolean());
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
            var pages = bundle.Records.Select(r => r.Properties?.GetValueOrDefault("atlas")).Where(p => p != null).ToHashSet();
            foreach (var r in bundle.Records)
            {
                if (pages.Contains(r.Id) || !decisions.GetValueOrDefault(r.Id, groups.Contains(r.Group)))
                {
                    continue;
                }

                int? Size(string dimension, string padded, int? fallback) =>
                                int.TryParse(r.Properties?.GetValueOrDefault(dimension) ?? r.Properties?.GetValueOrDefault(padded), out int n) ? n : fallback;
                var level = r.Texture?.Mips[0];
                assets.Add(new PublicAsset(package + ":" + r.Id, r.Type, r.Version,
                    Size("width", "contentWidth", level?.Width), Size("height", "contentHeight", level?.Height), r.Group));
            }
            var result = new GameProfile(opts.GetProperty("gameId").GetString(), opts.GetProperty("resourceApiVersion").GetInt32(), assets.ToArray())
            {
                Name = opts.TryGetProperty("name", out var name) ? name.GetString() : null,
                AdditionalTypes = Strings("additionalTypes")
            };
            return GameProfile.Parse(result.ToJson());
        }
    }
}
