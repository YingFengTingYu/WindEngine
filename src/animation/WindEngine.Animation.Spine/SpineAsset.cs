#nullable enable annotations
using WindEngine.IO;
using global::Spine;
using System;
using System.IO;
using System.Text;

namespace WindEngine.Animation.Spine
{
    public sealed class SpineAsset : IDisposable
    {
        private bool disposed;
        private SpineAsset(SpineAssetDefinition definition, Atlas atlas, SkeletonData skeletonData)
        {
            Definition = definition;
            Atlas = atlas;
            SkeletonData = skeletonData;
            AnimationStateData = new AnimationStateData(skeletonData);
        }

        public SpineAssetDefinition Definition { get; }
        public Atlas Atlas { get; }
        public SkeletonData SkeletonData { get; }
        public AnimationStateData AnimationStateData { get; }

        internal static SpineAsset Load(SpineAssetDefinition definition, ISpineResourceProvider resources)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (resources == null)
            {
                throw new ArgumentNullException(nameof(resources));
            }

            SpineTextureLoader textureLoader = new(resources, definition.PageImages);
            Atlas atlas = null;
            try
            {
                using (Stream atlasStream = resources.Open(definition.AtlasId))
                {
                    using (StreamReader atlasReader = new(atlasStream, Encoding.UTF8, true, 1024, false))
                    {
                        string imagesDirectory = string.Empty;
                        atlas = new Atlas(atlasReader, imagesDirectory, textureLoader);
                    }
                }

                SkeletonData skeletonData = ReadSkeletonData(definition, resources, atlas);
                skeletonData.Name = definition.Id;
                return new SpineAsset(definition, atlas, skeletonData);
            }
            catch
            {
                atlas?.Dispose();
                throw;
            }
        }

        public SpineAnimation CreateAnimation()
        {
            PortableLibraryCompat.ThrowIfDisposed(disposed, this);
            return new SpineAnimation(this);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            Atlas.Dispose();
            disposed = true;
        }

        private static SkeletonData ReadSkeletonData(SpineAssetDefinition definition, ISpineResourceProvider resources, Atlas atlas)
        {
            SpineDataFormat dataFormat = definition.DataFormat;
            using Stream skeletonStream = resources.Open(definition.SkeletonId);
            if (dataFormat == SpineDataFormat.Auto)
            {
                long start = skeletonStream.Position;
                int first = skeletonStream.ReadByte();
                if (first == 0xEF && skeletonStream.ReadByte() == 0xBB && skeletonStream.ReadByte() == 0xBF)
                {
                    first = skeletonStream.ReadByte();
                }

                while (first is 9 or 10 or 13 or 32)
                {
                    first = skeletonStream.ReadByte();
                }

                dataFormat = first == '{' ? SpineDataFormat.Json : SpineDataFormat.Binary;
                skeletonStream.Position = start;
            }

            if (dataFormat == SpineDataFormat.Json)
            {
                SkeletonJson skeletonJson = new(atlas)
                {
                    Scale = definition.Scale
                };
                if (skeletonStream is ReadOnlyMemoryStream resident)
                {
                    using var text = new StringReader(resident.ReadUtf8TextToEnd());
                    return skeletonJson.ReadSkeletonData(text);
                }
                using StreamReader skeletonReader = new(skeletonStream, Encoding.UTF8, true, 1024, false);
                return skeletonJson.ReadSkeletonData(skeletonReader);
            }

            SkeletonBinary skeletonBinary = new(atlas)
            {
                Scale = definition.Scale
            };
            return skeletonBinary.ReadSkeletonData(skeletonStream);
        }
    }
}
