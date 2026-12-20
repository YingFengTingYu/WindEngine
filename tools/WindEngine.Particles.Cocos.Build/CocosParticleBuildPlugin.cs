using WindEngine.Build;
using WindEngine.Resources;

namespace WindEngine.Particles.Cocos.Build
{
    public sealed class CocosParticleBuildPlugin : IResourceBuildPlugin
    {
        public void Register(IResourceCompilerRegistry registry) => registry.Register(new CocosParticleCompiler());
    }

    public sealed class CocosParticleCompiler : IResourceCompiler, IResourceBuildInputs
    {
        IEnumerable<string> IResourceBuildInputs.GetAdditionalInputs(ResourceBuildInput input) => [];

        public string Type => "wind.cocos-particle";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.Particles.Cocos.ParticleAsset";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            using FileStream stream = File.OpenRead(input.SourceFile);
            CocosParticleImport imported = CocosParticlePlist.Read(stream);
            if (!input.Properties.TryGetValue("texture", out string texture) || string.IsNullOrWhiteSpace(texture))
            {
                throw new InvalidDataException("Cocos particles require a 'texture' property containing an image resource ID. Extract embedded textureImageData before packing.");
            }
            // Validate the same identity syntax used by ResourceManager, without assuming a package name.
            _ = texture.Contains(':') ? ResourceId.Parse(texture) : new ResourceId("validation", texture);
            return new(input.Id, input.Group, Type, FormatVersion, ParticleDefinitionBinary.Write(imported.Definition),
                input.Properties, Dependencies: [texture]);
        }
    }
}
