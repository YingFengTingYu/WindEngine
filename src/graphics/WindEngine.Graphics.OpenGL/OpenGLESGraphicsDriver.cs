using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Graphics.OpenGL
{
    public sealed class OpenGLESGraphicsDriver : OpenGLGraphicsDriver
    {
        public OpenGLESGraphicsDriver(IGraphicsDriverHost host, OpenGLApi gl) : base(host, gl, true)
        {
        }
    }
}
