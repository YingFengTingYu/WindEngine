using WindEngine.Graphics.Imaging;
using global::Spine;
using System;
using System.Collections.Generic;
using System.IO;

namespace WindEngine.Animation.Spine
{
    internal sealed class SpineTextureLoader : TextureLoader
    {
        private readonly ISpineResourceProvider resources;
        private readonly IReadOnlyDictionary<string, string> pageImages;
        public SpineTextureLoader(ISpineResourceProvider resources, IReadOnlyDictionary<string, string> pageImages)
        {
            this.resources = resources;
            this.pageImages = pageImages;
        }

        public void Load(AtlasPage page, string path)
        {
            string normalizedPath = SpineAssetDefinition.NormalizePath(path);
            string pageName = SpineAssetDefinition.NormalizePath(page.name);
            string fileName = SpineAssetDefinition.NormalizePath(Path.GetFileName(path));
            if (!TryGetResourceId(normalizedPath, out string resourceId) && !TryGetResourceId(pageName, out resourceId) && !TryGetResourceId(fileName, out resourceId))
            {
                throw new InvalidDataException($"Spine atlas page '{page.name}' has no WindEngine image resource mapping.");
            }

            Image image = resources.GetImage(resourceId);
            page.rendererObject = image;
            page.pma = true;
            if (page.width <= 0)
            {
                page.width = Math.Max(1, (int)MathF.Round(image.GetWidth() * image.InvScale));
            }

            if (page.height <= 0)
            {
                page.height = Math.Max(1, (int)MathF.Round(image.GetHeight() * image.InvScale));
            }
        }

        public void Unload(object texture)
        {
            // ResourceManager owns WindEngine images and controls their group lifetime.
        }

        private bool TryGetResourceId(string key, out string resourceId)
        {
            return pageImages.TryGetValue(key, out resourceId);
        }
    }
}
