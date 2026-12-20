#nullable enable annotations
using System;
using System.Collections.Generic;
using WindEngine.Resources;

namespace WindEngine.Animation.Spine
{
    public sealed class SpineAssetDefinition
    {
        private readonly IReadOnlyDictionary<string, string> pageImages;
        public SpineAssetDefinition(string id, string skeletonId, string atlasId, IReadOnlyDictionary<string, string> pageImages, float scale = 1f, SpineDataFormat dataFormat = SpineDataFormat.Auto)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Spine asset id cannot be empty.", nameof(id));
            }

            if (string.IsNullOrWhiteSpace(skeletonId))
            {
                throw new ArgumentException("Spine skeleton resource ID cannot be empty.", nameof(skeletonId));
            }

            if (string.IsNullOrWhiteSpace(atlasId))
            {
                throw new ArgumentException("Spine atlas resource ID cannot be empty.", nameof(atlasId));
            }

            if (pageImages == null || pageImages.Count == 0)
            {
                throw new ArgumentException("At least one Spine atlas page image must be mapped.", nameof(pageImages));
            }

            if (!float.IsFinite(scale) || scale <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(scale), "Spine asset scale must be finite and positive.");
            }

            Dictionary<string, string> copiedPageImages = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in pageImages)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
                {
                    throw new ArgumentException("Spine atlas page names and image resource ids cannot be empty.", nameof(pageImages));
                }

                ValidateResourceId(pair.Value);
                copiedPageImages.Add(NormalizePath(pair.Key), pair.Value);
            }

            Id = id;
            ValidateResourceId(skeletonId);
            ValidateResourceId(atlasId);
            SkeletonId = skeletonId;
            AtlasId = atlasId;
            this.pageImages = copiedPageImages;
            Scale = scale;
            DataFormat = dataFormat;
        }

        public string Id { get; }
        public string SkeletonId { get; }
        public string AtlasId { get; }
        public IReadOnlyDictionary<string, string> PageImages => pageImages;
        public float Scale { get; }
        public SpineDataFormat DataFormat { get; }

        internal static string NormalizePath(string path)
        {
            return path.Replace('\\', '/').TrimStart('/');
        }

        private static void ValidateResourceId(string id)
        {
            _ = id.Contains(':') ? ResourceId.Parse(id) : new ResourceId("validation", id);
        }
    }
}
