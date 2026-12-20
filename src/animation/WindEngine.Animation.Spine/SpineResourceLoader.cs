#nullable enable annotations
using WindEngine.IO;
using WindEngine.App;
using WindEngine.Graphics.Imaging;
using System.Text.Json;
using WindEngine.Resources;

namespace WindEngine.Animation.Spine
{
    public static class SpineModule
    {
        public static void Register(Application app) => Register(app.Resources);
        public static void Register(ResourceManager resources)
        {
            resources.Register(new SpineResourceLoader());
            resources.MountAssetCatalog("wind.spine", "spine.catalog");
        }
    }

    public sealed class SpineResourceLoader : IResourceLoader<SpineAsset>
    {
        public string Type => "wind.spine";
        public int FormatVersion => 1;

        public SpineAsset Load(ResourceLoadContext context, ResourcePayload payload)
        {
            using JsonDocument document = JsonDocument.Parse(payload.Bytes);
            JsonElement root = document.RootElement;
            Dictionary<string, string> images = new(StringComparer.Ordinal);
            foreach (JsonProperty page in root.GetProperty("images").EnumerateObject())
            {
                images.Add(page.Name, page.Value.GetString());
            }

            SpineAssetDefinition definition = new(context.Descriptor.Id.ToString(), root.GetProperty("skeleton").GetString(), root.GetProperty("atlas").GetString(), images, root.TryGetProperty("scale", out JsonElement scale) ? scale.GetSingle() : 1f, root.TryGetProperty("format", out JsonElement format) ? Enum.Parse<SpineDataFormat>(format.GetString(), true) : SpineDataFormat.Auto);
            return SpineAsset.Load(definition, new Provider(context));
        }

        private sealed class Provider(ResourceLoadContext context) : ISpineResourceProvider
        {
            public Stream Open(string id) => new ReadOnlyMemoryStream(context.Require<BinaryResource>(context.Resolve(id)).Bytes);
            public Image GetImage(string id) => context.Require<Image>(context.Resolve(id));
        }
    }
}
