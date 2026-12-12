using WindEngine.IO;
using WindEngine.Graphics.Imaging;
using WindEngine.Resources;

namespace WindEngine.Particles.Cocos
{
    /// <summary>Keep the resource lease alive while drawing; the resource manager owns the texture.</summary>
    public sealed record ParticleAsset(ParticleDefinition Definition, Image Texture)
    {
        public ParticleSystem CreateSystem(uint seed = 1) => new(Definition, seed);
    }

    public sealed class CocosParticleResourceLoader : IResourceLoader<ParticleAsset>
    {
        public string Type => "wind.cocos-particle";
        public int FormatVersion => 1;

        public ParticleAsset Load(ResourceLoadContext context, ResourcePayload payload)
        {
            using ReadOnlyMemoryStream stream = new(payload.Bytes);
            ParticleDefinition definition = ParticleDefinitionBinary.Read(stream);
            string texture = context.Descriptor.Properties["texture"];
            ResourceId id = context.Resolve(texture);
            return new(definition, context.Require<Image>(id));
        }
    }
}
