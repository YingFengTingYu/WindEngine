using WindEngine.App;
using WindEngine.Resources;

namespace WindEngine.Particles.Cocos
{
    public static class CocosParticleModule
    {
        public static void Register(Application app) => Register(app.Resources);
        public static void Register(ResourceManager resources)
        {
            resources.Register(new CocosParticleResourceLoader());
        }
    }
}
