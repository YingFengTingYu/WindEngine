using WindEngine.Graphics.Drawing;
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using WindEngine.Resources;

namespace WindEngine.Fonts
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record FontSourceDefinition
    {
        [JsonPropertyName("resource")]
        public string Resource { get; set; } = string.Empty;

        [JsonPropertyName("scale")]
        public float Scale { get; set; } = 1f;

        [JsonPropertyName("normalize_height")]
        public bool NormalizeHeight { get; set; }

        public static void ValidateResource(string resource)
        {
            if (string.IsNullOrWhiteSpace(resource))
            {
                throw new InvalidDataException("A font source must name a resource ID.");
            }

            try
            {
                _ = resource.Contains(':') ? ResourceId.Parse(resource) : new ResourceId("validation", resource);
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException($"Invalid font resource ID: {resource}.", error);
            }
        }
    }

    // 与资源工具共享；不得依赖渲染设备或游戏初始化。
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public class FontLayerDefinition
    {
        [JsonPropertyName("sources")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public FontSourceDefinition[]? Sources { get; set; }

        [JsonPropertyName("font")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Font { get; set; }

        [JsonPropertyName("size")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? Size { get; set; }

        [JsonPropertyName("color")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int[]? Color { get; set; }

        [JsonPropertyName("offset")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float[]? Offset { get; set; }

        [JsonPropertyName("bold")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? Bold { get; set; }

        [JsonPropertyName("inset")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? Inset { get; set; }

        [JsonPropertyName("spacing")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? Spacing { get; set; }

        [JsonPropertyName("smoothing")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Smoothing { get; set; }

        [JsonPropertyName("fallback")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string[]? Fallback { get; set; }

        [JsonPropertyName("color_mode")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ColorMode { get; set; }

        [JsonPropertyName("name")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Name { get; set; }

        [JsonPropertyName("enabled")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Enabled { get; set; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class FontStyleDefinition : FontLayerDefinition
    {
        [JsonPropertyName("palette_index")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int PaletteIndex { get; set; }

        [JsonPropertyName("features")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, bool>? Features { get; set; }

        [JsonPropertyName("feature_values")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, int>? FeatureValues { get; set; }

        [JsonPropertyName("axes")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, float>? Axes { get; set; }

        [JsonPropertyName("family")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public FontFamilyMember[]? Family { get; set; }

        internal FontStyleDefinition SelectFace(FontFaceRequest request)
        {
            request.Validate();
            if (Family == null) return this;
            ValidateFamily();
            var selected = (FontStyleDefinition)MemberwiseClone();
            selected.Font = Family.MinBy(face => face.Rank(request))!.Resource;
            selected.Family = null;
            return selected;
        }

        private void ValidateFamily()
        {
            if (Family == null) return;
            if (Family.Length == 0 || Font != null || Sources != null)
                throw new InvalidDataException("font_style.family requires faces and cannot be combined with font or sources.");
            foreach (var face in Family)
            {
                if (face == null || face.Weight is < 1 or > 1000 || !float.IsFinite(face.Width) || face.Width <= 0)
                    throw new InvalidDataException("Invalid family face attributes.");
                FontSourceDefinition.ValidateResource(face.Resource);
            }
        }

        [JsonPropertyName("version")]
        public int Version { get; set; } = 1;

        [JsonPropertyName("layers")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public FontLayerDefinition[]? Layers { get; set; }

        [JsonPropertyName("layout_layer")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LayoutLayer { get; set; }

        [JsonPropertyName("line_spacing_offset")]
        public int LineSpacingOffset { get; set; }

        public ResolvedFontLayer[] Resolve(float defaultSize)
        {
            if (Version != 1)
            {
                throw new InvalidDataException($"font_style.version: unsupported version {Version}.");
            }

            FontFeatureSettings.Validate(Features);
            FontFeatureSettings.ValidateValues(FeatureValues);
            if (PaletteIndex is < 0 or >= ushort.MaxValue) throw new InvalidDataException("Invalid font palette index.");
            FontFaceRequest.ValidateAxes(Axes);
            ValidateFamily();
            Validate(this, "font_style");
            ValidateNumber(defaultSize, 1f, 2048f, "size");
            if (LineSpacingOffset < -256 || LineSpacingOffset > 256)
            {
                throw new InvalidDataException("font_style.line_spacing_offset must be between -256 and 256.");
            }

            FontLayerDefinition[] layers = Layers ?? [new FontLayerDefinition()];
            if (layers.Length == 0 || layers.Length > 8)
            {
                throw new InvalidDataException("font_style.layers must contain 1 to 8 layers.");
            }

            HashSet<string> names = new(StringComparer.Ordinal);
            ResolvedFontLayer[] result = new ResolvedFontLayer[layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                FontLayerDefinition layer = layers[i] ?? throw new InvalidDataException($"font_style.layers[{i}] cannot be null.");
                Validate(layer, $"font_style.layers[{i}]");
                string name = layer.Name ?? i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!names.Add(name))
                {
                    throw new InvalidDataException($"font_style.layers[{i}].name: duplicate name '{name}'.");
                }

                int[] color = layer.Color ?? Color ?? [255, 255, 255, 255];
                float[] offset = layer.Offset ?? Offset ?? [0f, 0f];
                result[i] = new ResolvedFontLayer(name, layer.Font ?? Font, layer.Size ?? Size ?? defaultSize, color[0], color[1], color[2], color[3], offset[0], offset[1], layer.Bold ?? Bold ?? 0f, layer.Spacing ?? Spacing ?? 0f, layer.Smoothing ?? Smoothing ?? true, (string[])(layer.Fallback ?? Fallback ?? []).Clone(), (layer.ColorMode ?? ColorMode ?? "multiply") == "fixed_rgb", layer.Enabled ?? Enabled ?? true, (layer.Sources ?? Sources)?.Select(source => source with { }).ToArray(), layer.Inset ?? Inset ?? 0f);
                if (result[i].Sources != null && (result[i].Font != null || result[i].Fallback.Length != 0))
                {
                    throw new InvalidDataException("font_style.sources cannot be combined with font/fallback resource IDs.");
                }
            }

            if (LayoutLayer != null && !names.Contains(LayoutLayer))
            {
                throw new InvalidDataException($"font_style.layout_layer: unknown layer '{LayoutLayer}'.");
            }

            return result;
        }

        public static FontStyleDefinition Parse(string json)
        {
            return JsonSerializer.Deserialize(json, FontStyleJsonContext.Default.FontStyleDefinition) ?? throw new InvalidDataException("font_style cannot be null.");
        }

        public string ToJson()
        {
            return JsonSerializer.Serialize(this, FontStyleJsonContext.Default.FontStyleDefinition);
        }

        private static void Validate(FontLayerDefinition layer, string path)
        {
            if (layer.Sources != null)
            {
                if (layer.Sources.Length is < 1 or > 16)
                {
                    throw new InvalidDataException(path + ".sources must contain 1 to 16 font files.");
                }

                foreach (FontSourceDefinition source in layer.Sources)
                {
                    if (source == null)
                    {
                        throw new InvalidDataException(path + ".sources cannot contain null.");
                    }

                    FontSourceDefinition.ValidateResource(source.Resource);
                    ValidateNumber(source.Scale, 0.1f, 4f, path + ".sources.scale");
                }
            }

            if (layer.Font != null)
            {
                ValidateFontId(layer.Font, path + ".font");
            }

            if (layer.Size.HasValue)
            {
                ValidateNumber(layer.Size.Value, 1f, 2048f, path + ".size");
            }

            if (layer.Bold.HasValue)
            {
                ValidateNumber(layer.Bold.Value, 0f, 16f, path + ".bold");
            }

            if (layer.Inset.HasValue)
            {
                ValidateNumber(layer.Inset.Value, 0f, 16f, path + ".inset");
            }

            if (layer.Spacing.HasValue)
            {
                ValidateNumber(layer.Spacing.Value, -64f, 128f, path + ".spacing");
            }

            if (layer.Offset != null)
            {
                if (layer.Offset.Length != 2)
                {
                    throw new InvalidDataException(path + ".offset must contain X and Y.");
                }

                ValidateNumber(layer.Offset[0], -256f, 256f, path + ".offset[0]");
                ValidateNumber(layer.Offset[1], -256f, 256f, path + ".offset[1]");
            }

            if (layer.Color != null)
            {
                if (layer.Color.Length != 4)
                {
                    throw new InvalidDataException(path + ".color must contain R, G, B and A.");
                }

                foreach (int channel in layer.Color)
                {
                    if (channel < 0 || channel > 255)
                    {
                        throw new InvalidDataException(path + ".color channels must be between 0 and 255.");
                    }
                }
            }

            if (layer.ColorMode != null && layer.ColorMode != "multiply" && layer.ColorMode != "fixed_rgb")
            {
                throw new InvalidDataException(path + ".color_mode must be multiply or fixed_rgb.");
            }

            if (layer.Name != null && (string.IsNullOrWhiteSpace(layer.Name) || layer.Name.Length > 64))
            {
                throw new InvalidDataException(path + ".name must contain 1 to 64 characters.");
            }

            if (layer.Fallback != null)
            {
                if (layer.Fallback.Length > 8)
                {
                    throw new InvalidDataException(path + ".fallback can contain at most 8 font IDs.");
                }

                foreach (string id in layer.Fallback)
                {
                    ValidateFontId(id, path + ".fallback");
                }
            }
        }

        private static void ValidateNumber(float number, float min, float max, string path)
        {
            if (!float.IsFinite(number) || number < min || number > max)
            {
                throw new InvalidDataException($"{path} must be finite and between {min} and {max}.");
            }
        }

        private static void ValidateFontId(string? id, string path)
        {
            FontSourceDefinition.ValidateResource(id ?? string.Empty);
        }

        public IEnumerable<string> GetResourceIds()
        {
            return Resolve(Size ?? 16).SelectMany(layer => layer.Sources != null ? layer.Sources.Select(source => source.Resource) : new[] { layer.Font }.Concat(layer.Fallback).Where(id => id != null)!).Concat(Family?.Select(face => face.Resource) ?? []).Distinct(StringComparer.Ordinal)!;
        }
    }

    public sealed record ResolvedFontLayer(string Name, string? Font, float Size, int Red, int Green, int Blue, int Alpha, float OffsetX, float OffsetY, float Bold, float Spacing, bool Smoothing, string[] Fallback, bool FixedRgb, bool Enabled, FontSourceDefinition[]? Sources = null, float Inset = 0f)
    {
        public bool NeedsOwnFile(string? id) => Sources == null && (Font == null || Font == id);
    }

    [JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(FontStyleDefinition))]
    public partial class FontStyleJsonContext : JsonSerializerContext
    {
    }
}
