using WindEngine.Graphics.OpenGL.Bindings;
using GL = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;

namespace WindEngine.Graphics.OpenGL
{
    public unsafe partial class OpenGLGraphicsDriver
    {
        private uint CreateProgram()
        {
            uint vertexShader = CompileShader(ShaderType.VertexShader, """
                #version 150 core
                in vec2 aPosition;
                in vec2 aTexCoord;
                in vec4 aColor;
                out vec2 vTexCoord;
                out vec4 vColor;
                void main()
                {
                    gl_Position = vec4(aPosition, 0.0, 1.0);
                    vTexCoord = aTexCoord;
                    vColor = aColor;
                }
                """);
            uint fragmentShader = CompileShader(ShaderType.FragmentShader, """
                #version 150 core
                uniform sampler2D uTexture;
                uniform int uUseTexture;
                in vec2 vTexCoord;
                in vec4 vColor;
                out vec4 fragColor;

                void main()
                {
                    vec4 color = vColor;
                    if (uUseTexture != 0)
                    {
                        vec4 texel = texture(uTexture, vTexCoord);
                        color *= texel;
                    }
                    fragColor = color;
                }
                """);
            return LinkProgram(vertexShader, fragmentShader, "OpenGL program");
        }

        private uint CreateGlesProgram()
        {
            uint vertexShader = CompileShader(ShaderType.VertexShader, """
                attribute vec2 aPosition;
                attribute vec2 aTexCoord;
                attribute vec4 aColor;
                varying vec2 vTexCoord;
                varying vec4 vColor;
                void main()
                {
                    gl_Position = vec4(aPosition, 0.0, 1.0);
                    vTexCoord = aTexCoord;
                    vColor = aColor;
                }
                """);
            uint fragmentShader = CompileShader(ShaderType.FragmentShader, """
                precision mediump float;
                uniform sampler2D uTexture;
                uniform int uUseTexture;
                varying vec2 vTexCoord;
                varying vec4 vColor;

                void main()
                {
                    vec4 color = vColor;
                    if (uUseTexture != 0)
                    {
                        vec4 texel = texture2D(uTexture, vTexCoord);
                        color *= texel;
                    }
                    gl_FragColor = color;
                }
                """);
            return LinkProgram(vertexShader, fragmentShader, "OpenGL program");
        }
    }
}
