using WindEngine.Graphics.Rendering;
namespace WindEngine.Resources.Loaders;

public sealed class RenderEffectResourceLoader : IResourceLoader<RenderEffectDefinition>
{
    public string Type => "wind.effect";
    public int FormatVersion => 1;

    public RenderEffectDefinition Load(ResourceLoadContext context, ResourcePayload payload)
    {
        RenderEffectDefinition definition = new();
        if (!definition.LoadFromMemory(payload.Bytes, context.Descriptor.Path))
        {
            throw new InvalidDataException(definition.LastError);
        }

        return definition;
    }
}
