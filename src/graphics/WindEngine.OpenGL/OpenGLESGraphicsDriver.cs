using WindEngine.OpenGLBindings;

namespace WindEngine
{
    public sealed class OpenGLESGraphicsDriver : OpenGLGraphicsDriver
    {
        public OpenGLESGraphicsDriver(IGraphicsDriverHost host, OpenGLApi gl) : base(host, gl, true)
        {
        }
    }
}
