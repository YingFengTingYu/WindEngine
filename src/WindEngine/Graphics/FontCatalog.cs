namespace WindEngine
{
    public sealed class FontCatalog : IDisposable
    {
        private readonly StbFontData data;
        private readonly RenderContext render;
        private readonly ResourceManager resources;
        private readonly EngineResources engineResources;
        private readonly Localization localization;
        private readonly List<ResourceLease<FontAsset>> leases = new();
        private readonly List<(TrueTypeFont Font, string Culture)> fonts = new();
        private readonly Dictionary<int, StbFontFace[]> fallbackChains = new();
        private bool disposed;
        public string Culture { get; private set; } = "zh-CN";

        public FontCatalog(RenderContext render, ResourceManager resources, Localization localization = null)
        {
            this.render = render;
            this.resources = resources;
            data = new StbFontData(render);
            engineResources = new EngineResources(resources);
            this.localization = localization;
            if (localization != null)
            {
                Culture = localization.Culture;
                localization.Changed += OnCultureChanged;
            }
        }

        // A null culture follows Localization; an explicit culture stays fixed for this font.
        public TrueTypeFont Create(float size, int stroke = 0, string culture = null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!float.IsFinite(size) || size <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(size));
            }

            StbFontFace[] faces = GetFallbacks(culture ?? Culture);
            TrueTypeFont font = new(size, stroke, null, data, _ => null, faces);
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
                        if (axes.Count > 0 && FontVariations.Instantiate(asset, axes) is { } instance)
                            return customData.LoadFace(instance);
                    }
                    return customData.LoadResidentFace(asset.Bytes, asset.FaceIndex);
                }, GetFallbacks(culture ?? Culture));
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
                "ar" => "ARA ", "he" => "IWR ", "hi" => "HIN ", "mr" => "MAR ", "ur" => "URD ", "fa" => "FAR ",
                "ja" => "JAN ", "ko" => "KOR ", "tr" => "TRK ", "en" => "ENG ",
                "zh" => GetCjkFaceIndex(name) switch { 4 => "ZHH ", 3 => "ZHT ", _ => "ZHS " }, _ => null
            };
        }

        private void Track(TrueTypeFont font, string culture, StbFontData customData = null, IDisposable lease = null)
        {
            font.ReplaceFallbackFaces(GetFallbacks(culture ?? Culture), LanguageTag(culture ?? Culture));
            fonts.Add((font, culture));
            font.OnDisposed = () =>
            {
                fonts.Remove((font, culture));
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

            StbFontFace[] faces = fonts.Count == 0 ? null : GetFallbacks(culture);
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
        private StbFontFace[] GetFallbacks(string culture)
        {
            int faceIndex = GetCjkFaceIndex(culture);
            if (fallbackChains.TryGetValue(faceIndex, out StbFontFace[] cached))
            {
                return cached;
            }

            if (leases.Count == 0)
            {
                List<ResourceLease<FontAsset>> acquired = new();
                try
                {
                    acquired.Add(engineResources.NotoSansCjk.Load());
                    acquired.Add(engineResources.NotoSansSymbols2.Load());
                    acquired.Add(engineResources.NotoEmoji.Load());
                    acquired.Add(engineResources.NotoColorEmoji.Load());
                    acquired.Add(engineResources.NotoSansArabic.Load());
                    acquired.Add(engineResources.NotoSansHebrew.Load());
                    acquired.Add(engineResources.NotoSansDevanagari.Load());
                    leases.AddRange(acquired);
                }
                catch
                {
                    foreach (ResourceLease<FontAsset> lease in acquired)
                    {
                        lease.Dispose();
                    }

                    throw;
                }
            }

            StbFontFace[] faces = leases.Select((lease, index) => data.LoadResidentFace(lease.Value.Bytes, index == 0 ? faceIndex : lease.Value.FaceIndex)).ToArray();
            fallbackChains.Add(faceIndex, faces);
            return faces;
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
            foreach (ResourceLease<FontAsset> lease in leases)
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
