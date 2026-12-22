using WindEngine.Assets.Catalog;
using System.Text.Json;
using System.Text.Json.Serialization;
using WindEngine.Resources;
using WindEngine.Textures.Layout;
using System.Numerics;
using WindEngine.Graphics.Imaging;

namespace WindEngine.ResourcePacks
{
    public sealed record VariantLayout(ResourceVariant Variant, int? Width, int? Height,
        int? Cols, int? Rows, int? OffsetX, int? OffsetY, ImageAnimationDefinition? AnimInfo);

    public sealed record PublicAsset(string Id, string Type, int Version = 1, int? Width = null, int? Height = null,
        string? Group = null, int? Cols = null, int? Rows = null, int? OffsetX = null, int? OffsetY = null)
    {
        public ImageAnimationDefinition? AnimInfo { get; init; }

        /// <summary>Trusted selection rules for this replacement target. Player packs can replace only exposed IDs.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ResourceVariant[]? Variants { get; init; }

        public VariantLayout[]? Layouts { get; init; }

        public PublicAsset ForVariant(ResourceVariant? variant)
        {
            if (variant == null || Layouts == null) return this;
            var match = Layouts.FirstOrDefault(item => item.Variant.Normalize() == variant.Normalize());
            return match == null ? this : this with
            {
                Width = match.Width, Height = match.Height, Cols = match.Cols, Rows = match.Rows,
                OffsetX = match.OffsetX, OffsetY = match.OffsetY, AnimInfo = match.AnimInfo
            };
        }

        internal ImageLayout Layout => new(Width, Height, Cols ?? 1, Rows ?? 1, OffsetX ?? 0, OffsetY ?? 0, AnimInfo);
    }

    /// <summary>Publish a copy for Studio. Games must construct their policy from trusted build data.</summary>
    public sealed record GameProfile(string GameId, int ResourceApiVersion, PublicAsset[] Resources)
    {
        public string? Name { get; set; }
        public string[] AdditionalTypes { get; set; } = [];
        public Dictionary<string, string[]>? AllowedProperties { get; init; }
        public string ToJson() => JsonSerializer.Serialize(this, PackJson.Default.GameProfile);

        public static GameProfile Parse(string json)
        {
            var profile = JsonSerializer.Deserialize(json, PackJson.Default.GameProfile) ?? throw new InvalidDataException("Empty game profile.");
            PackManifest.CheckName(profile.GameId);
            if (profile.ResourceApiVersion < 1 || profile.Resources == null || profile.AdditionalTypes == null)
            {
                throw new InvalidDataException("Invalid game profile.");
            }

            if (profile.AllowedProperties?.Any(p => string.IsNullOrWhiteSpace(p.Key) ||
                p.Value == null || p.Value.Any(string.IsNullOrWhiteSpace)) == true)
                throw new InvalidDataException("Invalid allowedProperties in game profile.");
            var seen = new HashSet<ResourceId>();
            foreach (var r in profile.Resources)
            {
                if (r == null || !seen.Add(ResourceId.Parse(r.Id)) || string.IsNullOrWhiteSpace(r.Type) ||
                    r.Version < 1 || r.Width is < 1 || r.Height is < 1)
                {
                    throw new InvalidDataException($"Invalid or duplicate public resource: {r?.Id}");
                }
                if (r.Variants != null) ResourceVariant.Validate(r.Variants);
                if (r.Layouts != null)
                {
                    if (r.Type != "wind.image" || r.Variants == null)
                        throw new InvalidDataException($"Unexpected variant layouts for {r.Id}.");
                    ResourceVariant.Validate(r.Layouts.Select(l => l.Variant));
                    foreach (var layout in r.Layouts)
                    {
                        if (!r.Variants.Contains(layout.Variant)) throw new InvalidDataException($"Unknown variant for {r.Id}.");
                        r.ForVariant(layout.Variant).Layout.Validate(r.Id);
                    }
                }
                if (r.Type == "wind.image") r.Layout.Validate(r.Id);
                else if (r.AnimInfo != null) throw new InvalidDataException($"Only images accept animInfo: {r.Id}.");
            }
            return profile;
        }
    }

    public sealed record PackDependency(string Id, string MinimumVersion);
    public sealed record PackAsset(string Id, string Type, string Source, string? Target = null, string Group = "main",
        int Version = 1, int? LogicalWidth = null, int? LogicalHeight = null,
        int? Cols = null, int? Rows = null, int? OffsetX = null, int? OffsetY = null)
    {
        public ImageAnimationDefinition? AnimInfo { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ResourceVariant? Variant { get; init; }
        public string? Format { get; init; }
        public int? MaxSize { get; init; }
        public bool? Mipmaps { get; init; }
        public string? Oversize { get; init; }
        public Dictionary<string, JsonElement>? Properties { get; init; }

        internal void ValidateSettings(GameProfile profile)
        {
            if (Type != "wind.image" && (Format != null || MaxSize != null || Mipmaps != null || Oversize != null))
                throw new InvalidDataException($"Only images accept texture settings: {Id}.");
            if (Format != null && string.IsNullOrWhiteSpace(Format) || Oversize is not (null or "resize" or "error") ||
                MaxSize is int size && (size < 4 || size > TextureLayout.MaxSide || !BitOperations.IsPow2(size)))
                throw new InvalidDataException($"Invalid texture settings: {Id}.");
            if (Properties == null) return;
            foreach (var (key, value) in Properties)
            {
                if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException($"Expected a scalar for {Id}.properties.{key}.");
                bool valid = (Type, key) switch
                {
                    ("wind.image", "colorSpace") => value.ValueKind == JsonValueKind.String && value.GetString() is "linear" or "srgb",
                    ("wind.image", "alpha") => value.ValueKind == JsonValueKind.String && value.GetString() is "opaque" or "premultiplied",
                    ("wind.font", "face_index") => int.TryParse(value.ToString(), out int face) && face >= 0,
                    ("wind.font", "layout_metrics") => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                    ("wind.image", _) => false,
                    _ => profile.AllowedProperties?.TryGetValue(Type, out var names) == true &&
                        names.Contains(key, StringComparer.Ordinal)
                };
                if (!valid) throw new InvalidDataException($"Invalid or disallowed property: {Id}.properties.{key}.");
            }
        }

        internal ImageLayout ResolveLayout(IReadOnlyDictionary<string, PublicAsset> exposed)
        {
            var layout = new ImageLayout(LogicalWidth, LogicalHeight, Cols ?? 1, Rows ?? 1, OffsetX ?? 0, OffsetY ?? 0, AnimInfo);
            if (Target != null)
            {
                var original = exposed[Target].ForVariant(Variant).Layout;
                layout = new(LogicalWidth ?? original.LogicalWidth, LogicalHeight ?? original.LogicalHeight,
                    Cols ?? original.Cols, Rows ?? original.Rows, OffsetX ?? original.OffsetX, OffsetY ?? original.OffsetY, original.AnimInfo);
                if (layout != original)
                    throw new InvalidDataException($"Image layout must match {Target}.");
                if (AnimInfo != null) layout = layout with { AnimInfo = AnimInfo };
            }
            layout.Validate(Id);
            return layout;
        }
    }

    public sealed record PackSprite(string Id, string Source, string? Target = null,
        int? LogicalWidth = null, int? LogicalHeight = null, int? Cols = null, int? Rows = null,
        int? OffsetX = null, int? OffsetY = null, ImageAnimationDefinition? AnimInfo = null)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ResourceVariant? Variant { get; init; }

        public PackAsset ToAsset(string group) => new(Id, "wind.image", Source, Target, group, 1,
            LogicalWidth, LogicalHeight, Cols, Rows, OffsetX, OffsetY) { AnimInfo = AnimInfo, Variant = Variant };

        public static PackSprite FromAsset(PackAsset asset)
        {
            if (asset.Type != "wind.image" || asset.Version != 1 || asset.Format != null || asset.MaxSize != null ||
                asset.Mipmaps != null || asset.Oversize != null || asset.Properties?.Count > 0 ||
                Path.GetExtension(asset.Source).Equals(".ktx2", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Only source images without individual texture settings can join an atlas: {asset.Id}.");
            return new(asset.Id, asset.Source, asset.Target, asset.LogicalWidth, asset.LogicalHeight, asset.Cols,
                asset.Rows, asset.OffsetX, asset.OffsetY, asset.AnimInfo) { Variant = asset.Variant };
        }
    }

    public sealed record PackAtlas(string Id, string Group, PackSprite[] Images, string? Format = null,
        int? MaxSize = null, int? Padding = null, bool? Mipmaps = null)
    {
        internal string PageId(int index) => Id + "Page" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Paths are project-relative. In an archive they are labels only, never extraction destinations.</summary>
    public sealed record PackManifest
    {
        public int Format { get; set; } = 1;
        public string Id { get; set; } = string.Empty;
        public string? Name { get; set; }
        public string Version { get; set; } = "1.0.0";
        public string GameId { get; set; } = string.Empty;
        public int ResourceApiVersion { get; set; } = 1;
        public PackAsset[] Resources { get; set; } = [];
        public PackAtlas[] Atlases { get; set; } = [];
        [JsonIgnore] public IEnumerable<PackAsset> AllAssets =>
            Resources.Concat(Atlases.SelectMany(atlas => atlas.Images.Select(sprite => sprite.ToAsset(atlas.Group))));
        public PackDependency[] Dependencies { get; set; } = [];
        public string[] Code { get; set; } = [];
        public string TextureFormat { get; set; } = "rgba8888";
        public int MaxTextureSize { get; set; } = 4096;
        [JsonIgnore] public bool IsMod => Code.Length != 0;
        [JsonIgnore] public string Extension => IsMod ? ".wmod" : ".wpack";
        public string ToJson() => JsonSerializer.Serialize(this, PackJson.Default.PackManifest);

        public static PackManifest Parse(string json) =>
            JsonSerializer.Deserialize(json, PackJson.Default.PackManifest) ?? throw new InvalidDataException("Empty project.");

        private static bool NameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-';

        internal static void CheckName(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 128 || !char.IsAsciiLetterOrDigit(id[0]) || !id.All(NameChar))
            {
                throw new InvalidDataException($"Invalid ID: {id}");
            }
        }

        public static void CheckPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 512 || path.Contains(':') || path.Contains('\\') ||
                path.Any(char.IsControl) || path.Split('/').Any(x => x is "" or "." or ".." || x != x.Trim() || x.EndsWith('.')))
            {
                throw new InvalidDataException($"Expected a project-relative path: {path}");
            }
        }

        public void Validate(GameProfile profile)
        {
            CheckName(Id);
            CheckName(GameId);
            if (Format != 1 || Id == "engine" || !System.Version.TryParse(Version, out _) ||
                string.IsNullOrWhiteSpace(Name) || Name.Length > 160 || ResourceApiVersion < 1 ||
                Resources == null || Atlases == null || string.IsNullOrWhiteSpace(TextureFormat) ||
                MaxTextureSize < 4 || MaxTextureSize > TextureLayout.MaxSide || !BitOperations.IsPow2(MaxTextureSize) ||
                Code == null || Dependencies == null || Code.Length > 128 || Dependencies.Length > 128)
            {
                throw new InvalidDataException("Invalid manifest, version or project name.");
            }

            if (GameId != profile.GameId || ResourceApiVersion != profile.ResourceApiVersion)
            {
                throw new InvalidDataException($"Expected {profile.GameId} resource API {profile.ResourceApiVersion}.");
            }

            var exposed = profile.Resources.ToDictionary(item => item.Id, StringComparer.Ordinal);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var targets = new HashSet<(string, ResourceVariant?)>();
            foreach (var atlas in Atlases)
            {
                if (atlas == null || string.IsNullOrWhiteSpace(atlas.Id) || string.IsNullOrWhiteSpace(atlas.Group) ||
                    !ids.Add(atlas.Id) || atlas.Images is not { Length: > 0 } || atlas.Images.Any(sprite => sprite == null) ||
                    atlas.Format != null && string.IsNullOrWhiteSpace(atlas.Format) ||
                    atlas.MaxSize is < 4 or > TextureLayout.MaxSide || atlas.Padding is < 1 or > 16)
                    throw new InvalidDataException($"Invalid or duplicate atlas: {atlas?.Id}.");
                _ = new ResourceId(Id, atlas.Id);
                for (int i = 0; i < atlas.Images.Length; i++)
                    if (!ids.Add(atlas.PageId(i))) throw new InvalidDataException($"Conflicting atlas page: {atlas.Id}.");
            }
            if (!IsMod && Resources.Length == 0 && Atlases.Length == 0)
            {
                throw new InvalidDataException("A resource pack needs at least one asset.");
            }

            foreach (var item in AllAssets)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Type) || string.IsNullOrWhiteSpace(item.Group) ||
                    item.Id == null ||
                    item.Version < 1 || !ids.Add(item.Id))
                {
                    throw new InvalidDataException($"Invalid or duplicate asset: {item?.Id}");
                }

                _ = new ResourceId(Id, item.Id);
                CheckPath(item.Source);
                item.ValidateSettings(profile);
                if (item.Target != null)
                {
                    if (!targets.Add((item.Target, item.Variant?.Normalize())) || !exposed.TryGetValue(item.Target, out var definition) ||
                        item.Variant != null && definition.Variants?.Any(v => v.Normalize() == item.Variant.Normalize()) != true ||
                        definition.Type != item.Type || definition.Version != item.Version)
                    {
                        throw new InvalidDataException($"Override not permitted or incompatible: {item.Target}");
                    }
                }
                else if (item.Variant != null || !profile.AdditionalTypes.Contains(item.Type, StringComparer.Ordinal))
                {
                    throw new InvalidDataException($"Private asset type not allowed: {item.Type}");
                }
                if (item.Type == "wind.image") item.ResolveLayout(exposed);
                else if (item.LogicalWidth != null || item.LogicalHeight != null || item.Cols != null ||
                    item.Rows != null || item.OffsetX != null || item.OffsetY != null || item.AnimInfo != null)
                    throw new InvalidDataException($"Only images accept layout fields: {item.Id}.");
            }
            var packages = new HashSet<string>(StringComparer.Ordinal) { Id };
            foreach (var dependency in Dependencies)
            {
                CheckName(dependency.Id);
                if (!packages.Add(dependency.Id) || !System.Version.TryParse(dependency.MinimumVersion, out _))
                {
                    throw new InvalidDataException($"Invalid dependency: {dependency.Id}");
                }
            }
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in Code)
            {
                CheckPath(path);
                if (!paths.Add(path))
                {
                    throw new InvalidDataException($"Duplicate mod file: {path}");
                }
            }
            if (IsMod && Path.GetExtension(Code[0]).ToLowerInvariant() is not (".lua" or ".js" or ".dll"))
            {
                throw new InvalidDataException("First mod file must be a Lua, JavaScript or DLL entry point.");
            }
        }
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
    [JsonSerializable(typeof(GameProfile))]
    [JsonSerializable(typeof(PackManifest))]
    internal partial class PackJson : JsonSerializerContext { }
}
