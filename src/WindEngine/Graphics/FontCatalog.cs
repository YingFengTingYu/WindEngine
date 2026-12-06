namespace WindEngine
{
    public sealed class FontCatalog : IDisposable
    {
        private readonly StbFontData data;
        private readonly RenderContext render;
        private readonly ResourceManager resources;
        private readonly EngineResources engineResources;
        internal DictionaryLineBreaks DictionaryBreaks { get; }
        private readonly Localization localization;
        private readonly Dictionary<ResourceRef<FontAsset>, ResourceLease<FontAsset>> leases = new();
        private readonly HashSet<StbFontData> customCaches = new();
        private readonly List<(TrueTypeFont Font, string Culture)> fonts = new();
        private readonly Dictionary<int, FontFallbackChain> fallbackChains = new();
        private bool disposed;
        public string Culture { get; private set; } = "zh-CN";

        public FontCatalog(RenderContext render, ResourceManager resources, Localization localization = null)
        {
            this.render = render;
            this.resources = resources;
            engineResources = new EngineResources(resources);
            UnicodeTextData.Initialize(engineResources.Unicode18);
            DictionaryBreaks = new(engineResources);
            data = new StbFontData(render);
            this.localization = localization;
            if (localization != null)
            {
                Culture = localization.Culture;
                localization.Changed += OnCultureChanged;
            }
        }

        // A null culture follows Localization; an explicit culture stays fixed for this font.
        public TrueTypeFont Create(float size, int stroke = 0, string culture = null) => Create(size, null, stroke, culture);

        public TrueTypeFont Create(float size, IReadOnlyDictionary<string, bool> features, int stroke = 0, string culture = null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!float.IsFinite(size) || size <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(size));
            }

            StbFontFace[] faces = [GetFallbacks(culture ?? Culture).Get(0)];
            TrueTypeFont font = new(size, stroke, null, data, _ => null, faces, features: features);
            Track(font, culture);
            return font;
        }

        public TrueTypeFont Create(ResourceRef<FontAsset> resource, float size, int stroke = 0, string culture = null)
        {
            ValidateReference(resource);
            ResourceLease<FontAsset> lease = resource.Load();
            return CreateCustom(lease, null, _ => lease.Value, size, stroke, culture);
        }

        public TrueTypeFont Create(ResourceRef<FontAsset> resource, FontFaceRequest request, float size, int stroke = 0, string culture = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.Validate();
            ValidateReference(resource);
            var lease = resource.Load();
            return CreateCustom(lease, null, _ => lease.Value, size, stroke, culture, request);
        }

        public TrueTypeFont Create(ResourceRef<FontStyle> resource, float defaultSize = 16, string culture = null)
        {
            return Create(resource, new FontFaceRequest(), defaultSize, culture);
        }

        public TrueTypeFont Create(ResourceRef<FontStyle> resource, FontFaceRequest request, float defaultSize = 16, string culture = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.Validate();
            ValidateReference(resource);
            ResourceLease<FontStyle> lease = resource.Load();
            FontStyleDefinition selected;
            try { selected = lease.Value.Definition.SelectFace(request); }
            catch { lease.Dispose(); throw; }
            return CreateCustom(lease, selected, id => lease.Value.Fonts[id], defaultSize, 0, culture, request);
        }

        private void ValidateReference<T>(ResourceRef<T> resource)
            where T : class
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(resource);
            if (!ReferenceEquals(resource.Manager, resources))
            {
                throw new ArgumentException("The font belongs to another application.", nameof(resource));
            }
        }

        private TrueTypeFont CreateCustom(IDisposable lease, FontStyleDefinition definition, Func<string, FontAsset> resolve, float size, int stroke, string culture, FontFaceRequest request = null)
        {
            StbFontData customData = new(render);
            try
            {
                TrueTypeFont font = new(size, stroke, definition, customData, id =>
                {
                    FontAsset asset = resolve(id);
                    if (asset == null) return null;
                    bool primary = definition == null || id == definition.Font || id == definition.Sources?.FirstOrDefault()?.Resource;
                    if (primary && (request != null || definition?.Axes != null))
                    {
                        var axes = new Dictionary<string, float>(definition?.Axes ?? [], StringComparer.Ordinal);
                        foreach (var axis in asset.GetVariationAxes())
                        {
                            if (request == null || axes.ContainsKey(axis.Tag)) continue;
                            if (axis.Tag == "wght") axes.Add(axis.Tag, request.Weight);
                            if (axis.Tag == "wdth") axes.Add(axis.Tag, request.Width);
                            if (axis.Tag == "ital") axes.Add(axis.Tag, request.Italic ? 1 : 0);
                        }
                        if (request?.Axes != null)
                            foreach (var (tag, value) in request.Axes) axes[tag] = value;
                        if (axes.Count > 0 && FontVariations.Instantiate(asset, axes, out var location) is { } instance)
                            return customData.LoadFace(instance, location: location);
                    }
                    return customData.LoadResidentFace(asset.Bytes, asset.FaceIndex);
                }, [], features: request?.Features);
                Track(font, culture, customData, lease);
                return font;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, () =>
                {
                    DisposalBatch cleanup = new();
                    cleanup.Dispose(customData);
                    cleanup.Dispose(lease);
                    cleanup.ThrowIfFailed();
                });
            }
        }

        private static string LanguageTag(string culture)
        {
            string name = culture.Replace('_', '-').ToLowerInvariant();
            return name.Split('-')[0] switch
            {
                "th" => "THA ", "bn" => "BEN ", "my" => "BRM ", "ar" => "ARA ", "he" => "IWR ", "hi" => "HIN ", "mr" => "MAR ", "ur" => "URD ", "fa" => "FAR ",
                "ja" => "JAN ", "ko" => "KOR ", "tr" => "TRK ", "en" => "ENG ",
                "zh" => GetCjkFaceIndex(name) switch { 4 => "ZHH ", 3 => "ZHT ", _ => "ZHS " }, _ => null
            };
        }

        private void Track(TrueTypeFont font, string culture, StbFontData customData = null, IDisposable lease = null)
        {
            font.DictionaryBreaks = DictionaryBreaks;
            font.ReplaceFallbackFaces(GetFallbacks(culture ?? Culture), LanguageTag(culture ?? Culture));
            if (customData != null) customCaches.Add(customData);
            fonts.Add((font, culture));
            font.OnDisposed = () =>
            {
                fonts.Remove((font, culture));
                if (customData != null) customCaches.Remove(customData);
                DisposalBatch cleanup = new();
                cleanup.Dispose(customData);
                cleanup.Dispose(lease);
                cleanup.ThrowIfFailed();
            };
        }

        public void SetCulture(string culture)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(culture);
            if (culture == Culture)
            {
                return;
            }

            FontFallbackChain faces = fonts.Count == 0 ? null : GetFallbacks(culture);
            Culture = culture;
            foreach ((TrueTypeFont font, string fixedCulture) in fonts)
            {
                if (fixedCulture == null)
                {
                    font.ReplaceFallbackFaces(faces, LanguageTag(Culture));
                }
                else
                {
                    font.ClearLayoutCache();
                }
            }
        }

        private void OnCultureChanged() => SetCulture(localization.Culture);
        private long atlasBudget = 64L * 1024 * 1024;
        public long AtlasBudgetBytes
        {
            get => atlasBudget;
            set { ArgumentOutOfRangeException.ThrowIfNegative(value); atlasBudget = value; }
        }
        public long AtlasBytes
        {
            get
            {
                long bytes = data.AtlasBytes;
                foreach (var cache in customCaches) bytes += cache.AtlasBytes;
                return bytes;
            }
        }
        // Call after submitting a frame; App does this after its driver finishes drawing.
        public void TrimAtlasCache()
        {
            while (AtlasBytes > atlasBudget)
            {
                var oldest = data;
                long stamp = data.OldestAtlas;
                foreach (var cache in customCaches)
                {
                    long candidate = cache.OldestAtlas;
                    if (candidate < stamp) { oldest = cache; stamp = candidate; }
                }
                if (stamp == long.MaxValue || !oldest.RetireAtlas(stamp)) break;
            }
        }
        public int LoadedDefaultFontCount { get { lock (leases) return leases.Count; } }
        private FontFallbackChain GetFallbacks(string culture)
        {
            int faceIndex = GetCjkFaceIndex(culture);
            if (!fallbackChains.TryGetValue(faceIndex, out var chain))
            {
                ResourceRef<FontAsset>[] resources = [engineResources.NotoSansCjk, engineResources.NotoColorEmoji, engineResources.Unifont, engineResources.UnifontUpper];
                chain = new(slot =>
                {
                    var resource = resources[slot];
                    ResourceLease<FontAsset> lease;
                    lock (leases)
                    {
                        ObjectDisposedException.ThrowIf(disposed, this);
                        if (!leases.TryGetValue(resource, out lease)) leases.Add(resource, lease = resource.Load());
                    }
                    return data.LoadResidentFace(lease.Value.Bytes, slot == 0 ? faceIndex : lease.Value.FaceIndex);
                }, slot =>
                {
                    if (!resources[slot].Entry.Descriptor.Properties.TryGetValue("layout_metrics", out string metrics))
                        return null;
                    using var decoder = new ZstdSharp.Decompressor();
                    return data.LoadFace(decoder.Unwrap(Convert.FromBase64String(metrics), 64 * 1024 * 1024));
                }, hasVerticalMeasurement: resources.Skip(1).All(resource =>
                    resource.Entry.Descriptor.Properties.GetValueOrDefault("layout_metrics_version") == "2"));
                fallbackChains.Add(faceIndex, chain);
            }
            return chain;
        }

        private static int GetCjkFaceIndex(string culture)
        {
            string name = culture.Replace('_', '-').ToLowerInvariant();
            if (name == "ja" || name.StartsWith("ja-", StringComparison.Ordinal))
            {
                return 0;
            }

            if (name == "ko" || name.StartsWith("ko-", StringComparison.Ordinal))
            {
                return 1;
            }

            if (name is "zh-hk" or "zh-mo" || name.StartsWith("zh-hant-hk", StringComparison.Ordinal))
            {
                return 4;
            }

            if (name == "zh-tw" || name.StartsWith("zh-hant", StringComparison.Ordinal))
            {
                return 3;
            }

            return 2;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            if (localization != null)
            {
                localization.Changed -= OnCultureChanged;
            }

            disposed = true;
            DisposalBatch cleanup = new();
            foreach ((TrueTypeFont font, _) in fonts.ToArray())
            {
                cleanup.Dispose(font);
            }

            cleanup.Dispose(data);
            foreach (ResourceLease<FontAsset> lease in leases.Values)
            {
                cleanup.Dispose(lease);
            }

            fonts.Clear();
            leases.Clear();
            fallbackChains.Clear();
            cleanup.ThrowIfFailed();
        }
    }
}
