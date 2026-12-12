using WindEngine.Resources;

namespace WindEngine.CocosParticle
{
    public static class CocosParticleModule
    {
        public static void Register(App app) => Register(app.Resources);
        public static void Register(ResourceManager resources)
        {
            resources.Register(new CocosParticleResourceLoader());
        }
    }
}
