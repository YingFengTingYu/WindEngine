using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.OpenGL;

public unsafe partial class OpenGLGraphicsDriver
{
    private bool legacyClamp;
    private FeatureSupport fixedNpot;
    private TextureCapabilities TextureLimits => new(MaxAssetTextureWidth, MaxAssetTextureHeight,
        gl.FixedFunction ? fixedNpot : isOpenGLES && RenderEffectApiVersion < 300 ? FeatureSupport.Limited : FeatureSupport.Native);

    GraphicsProfile IGraphicsProfileSource.Profile => new(TextureLimits.Npot,
        FixedFunction: gl.FixedFunction, NoTargets: !gl.HasFramebuffers, NoMeshes: gl.FixedFunction,
        NoMsaa: gl.FixedFunction || isOpenGLES && RenderEffectApiVersion < 300 &&
            !(IsExtensionPresent("GL_OES_rgb8_rgba8") && IsExtensionPresent("GL_ANGLE_framebuffer_multisample") &&
              IsExtensionPresent("GL_ANGLE_framebuffer_blit")),
        Submission: gl.FixedFunction && vertexBuffer == 0 ? GeometrySubmission.ClientArrays : GeometrySubmission.DynamicBuffers,
        MaxPrimitivesPerBatch: gl.FixedFunction ? MaxVertices / 3 : 0);

    private void InitializeFixedDrawing()
    {
        fixedNpot = (!isOpenGLES && gl.ContextVersion >= 200) || gl.IsExtensionPresent(
            isOpenGLES ? "GL_OES_texture_npot" : "GL_ARB_texture_non_power_of_two")
            ? FeatureSupport.Native : FeatureSupport.Emulated;
        legacyClamp = !isOpenGLES && gl.ContextVersion < 120 &&
            !gl.IsExtensionPresent("GL_EXT_texture_edge_clamp") && !gl.IsExtensionPresent("GL_SGIS_texture_edge_clamp");
        if (gl.HasFixedBuffers) vertexBuffer = gl.GenBuffer();
        gl.Enable(EnableCap.Blend);
        gl.Enable((EnableCap)GLEnum.Texture2D);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        gl.BlendFuncSeparate(GLEnum.One, GLEnum.OneMinusSrcAlpha, GLEnum.One, GLEnum.OneMinusSrcAlpha);
        SetViewport(BackBufferWidth, BackBufferHeight);
        UpdateVertexProjection();
        GetWhitePixelImage();
    }

    private void SubmitFixedDraws()
    {
        // Keep managed data pinned through the last draw when no VBO is available.
        fixed (GLVertex* data = vertices)
        {
            if (vertexBuffer != 0)
            {
                BindArrayBuffer(vertexBuffer);
                gl.BufferData(GLEnum.ArrayBuffer, checked((nuint)(vertexCount * sizeof(GLVertex))), data, GLEnum.DynamicDraw);
                if (gl.GetError() != 0)
                {
                    BindArrayBuffer(0);
                    gl.DeleteBuffer(vertexBuffer);
                    vertexBuffer = 0;
                }
            }
            gl.SetClientArrays(vertexBuffer == 0 ? (byte*)data : null, sizeof(GLVertex));
            for (int i = 0; i < pendingDrawCommandCount; i++)
            {
                ref var command = ref pendingDrawCommands[i];
                ApplyScissor(command.ScissorEnabled, command.ScissorRect);
                ApplyBlendMode(command.DrawMode);
                BindTexture2D((command.Texture ?? whitePixel.Texture).TextureId);
                bool lines = command.PrimitiveType == OpenGLPrimitiveType.Lines;
                int chunk = (MaxVertices / 3) * (lines ? 2 : 3);
                for (int start = 0; start < command.VertexCount; start += chunk)
                {
                    gl.DrawArrays(lines ? PrimitiveType.Lines : PrimitiveType.Triangles,
                        command.FirstVertex + start, (uint)Math.Min(command.VertexCount - start, chunk));
                    RenderDevice.Recorder?.RecordDraw(lines ? 0 : Math.Min(command.VertexCount - start, chunk) / 3, command.Texture);
                }
            }
        }
    }
}
