using WindEngine.Graphics.Rendering;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Sources;
using WindEngine.Resources;
using WindEngine.Text.Unicode;

namespace WindEngine.Fonts
{
    public sealed class FontCatalog : IDisposable
    {
        private readonly FontCache data;
        private readonly RenderContext render;
        private readonly ResourceManager resources;
        private readonly DefaultFontSources defaults;
        internal DictionaryLineBreaks DictionaryBreaks { get; }
        internal OpenTypeLanguages Languages { get; }
        private readonly Localization localization;
        private readonly HashSet<FontCache> customCaches = new();
        private readonly List<(TrueTypeFont Font, string Culture)> fonts = new();
        private bool disposed;
        public string Culture { get; private set; } = "zh-CN";

        public FontCatalog(RenderContext render, ResourceManager resources, Localization localization = null)
        {
            this.render = render;
            this.resources = resources;
            var engineResources = new EngineResources(resources);
            UnicodeTextData.Initialize(engineResources.Unicode18);
            DictionaryBreaks = new(engineResources);
            Languages = OpenTypeLanguages.Load(engineResources);
            data = new FontCache(render);
            defaults = new(engineResources, data);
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
            => Create(size, features, null, stroke, culture);

        public TrueTypeFont Create(float size, IReadOnlyDictionary<string, bool> features, IReadOnlyDictionary<string, int> featureValues,
            int stroke = 0, string culture = null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!float.IsFinite(size) || size <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(size));
            }

            var language = Languages.Resolve(culture ?? Culture);
            TrueTypeFont font = new(size, stroke, null, data, _ => null, features: features, featureValues: featureValues,
                fallbacks: defaults.GetFallbacks(language.CjkFace), language: language.Tags);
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
            var source = new CustomFontSource(render, lease, definition, resolve, request);
            try
            {
                var language = Languages.Resolve(culture ?? Culture);
                TrueTypeFont font = new(size, stroke, definition, source.Cache, source.Read,
                    features: request?.Features, featureValues: request?.FeatureValues,
                    fallbacks: defaults.GetFallbacks(language.CjkFace), language: language.Tags);
                Track(font, culture, source);
                return font;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, source.Dispose);
            }
        }

        private void Track(TrueTypeFont font, string culture, CustomFontSource source = null)
        {
            font.DictionaryBreaks = DictionaryBreaks;
            if (source != null) customCaches.Add(source.Cache);
            fonts.Add((font, culture));
            font.OnDisposed = () =>
            {
                fonts.Remove((font, culture));
                if (source != null) customCaches.Remove(source.Cache);
                source?.Dispose();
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

            var language = Languages.Resolve(culture);
            FontFallbackChain faces = fonts.Count == 0 ? null : defaults.GetFallbacks(language.CjkFace);
            Culture = culture;
            foreach ((TrueTypeFont font, string fixedCulture) in fonts)
            {
                if (fixedCulture == null)
                {
                    font.ReplaceFallbackFaces(faces, language.Tags);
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
                long bytes = data.Atlas.AtlasBytes;
                foreach (var cache in customCaches) bytes += cache.Atlas.AtlasBytes;
                return bytes;
            }
        }
        // Call after submitting a frame; App does this after its driver finishes drawing.
        public void TrimAtlasCache()
        {
            while (AtlasBytes > atlasBudget)
            {
                var oldest = data;
                long stamp = data.Atlas.OldestAtlas;
                foreach (var cache in customCaches)
                {
                    long candidate = cache.Atlas.OldestAtlas;
                    if (candidate < stamp) { oldest = cache; stamp = candidate; }
                }
                if (stamp == long.MaxValue || !oldest.Atlas.RetireAtlas(stamp)) break;
            }
        }
        public int LoadedDefaultFontCount => defaults.LoadedDefaultFontCount;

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
            cleanup.Dispose(defaults);
            fonts.Clear();
            cleanup.ThrowIfFailed();
        }
    }
}
