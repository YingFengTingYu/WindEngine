using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Graphics.OpenGL;

public unsafe partial class OpenGLGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly HashSet<NativeMesh> meshes = new();
    private NativeMesh boundMesh;
    private sealed record MeshProgram(uint Handle, int Matrix, int Tint, int Cutoff, int UvRegion, int RegionPixels, int Bones);
    private MeshProgram staticMeshProgram, skinMeshProgram, instanceProgram;
    public int MaxSkinJoints { get; private set; }

    public bool SupportsDepth24 => !isOpenGLES || RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_OES_depth24");

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, false, default, 0);

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, true, default, 0);

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        return CreateMesh(vertices, indices, false, weights, jointCount);
    }

    private IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        if (jointCount > 0)
        {
            // Some ES2 drivers report enough uniforms but cannot link a dynamically indexed bone array.
            // Report that capability once so the model loader can use dynamic vertices on this device.
            try { skinMeshProgram ??= CreateMeshProgram(true); }
            catch (InvalidOperationException error)
            {
                MaxSkinJoints = 0;
                throw new NotSupportedException("The GL context could not create its skinning program.", error);
            }
        }
        else
        {
            MeshVertex3D.Validate(vertices, indices);
            staticMeshProgram ??= CreateMeshProgram(false);
        }
        var mesh = new NativeMesh(this, indices.Length, dynamic ? vertices.Length : 0, jointCount);
        try
        {
            if (isOpenGLES && RenderEffectApiVersion < 300 && !IsExtensionPresent("GL_OES_element_index_uint"))
            {
                if (vertices.Length <= ushort.MaxValue + 1)
                {
                    var shortIndices = new ushort[indices.Length];
                    for (int i = 0; i < indices.Length; i++) shortIndices[i] = (ushort)BclCompat.ReadAt(indices,i);
                    mesh.IndexBuffer = UploadMeshBuffer<ushort>(GLEnum.ElementArrayBuffer, shortIndices);
                    mesh.IndexType = DrawElementsType.UnsignedShort;
                }
                else
                {
                    // ES2 requires only 16-bit indices. Retain the remap for later vertex replacements.
                    var expanded = new MeshVertex3D[indices.Length];
                    ExpandMeshVertices(vertices, indices, expanded);
                    if (jointCount != 0)
                    {
                        var expandedWeights = new MeshSkinWeights[indices.Length];
                        ExpandMeshVertices(weights, indices, expandedWeights);
                        weights = expandedWeights;
                    }
                    if (dynamic)
                    {
                        mesh.ExpansionIndices = indices.ToArray();
                        mesh.ExpandedVertices = expanded;
                    }
                    vertices = expanded;
                }
            }
            else
            {
                mesh.IndexBuffer = UploadMeshBuffer(GLEnum.ElementArrayBuffer, indices);
                mesh.IndexType = DrawElementsType.UnsignedInt;
            }

            mesh.VertexBuffer = UploadMeshBuffer(GLEnum.ArrayBuffer, vertices, dynamic ? GLEnum.DynamicDraw : GLEnum.StaticDraw);
            if (jointCount != 0) mesh.WeightBuffer = UploadMeshBuffer(GLEnum.ArrayBuffer, weights);
            meshes.Add(mesh);
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices.Length, mesh.IndexBuffer == 0 ? 0 : indices.Length,
                jointCount != 0, mesh.IndexType == DrawElementsType.UnsignedShort ? sizeof(ushort) : sizeof(uint));
            return mesh;
        }
        catch
        {
            ReleaseMesh(mesh);
            throw;
        }
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Driver != this)
            throw new ArgumentException("Mesh belongs to a different OpenGL device.", nameof(mesh));
        BclCompat.ThrowIfDisposed(geometry.VertexBuffer == 0, mesh);
        if (geometry.DynamicVertexCount == 0) throw new ArgumentException("Mesh is immutable.", nameof(mesh));
        if (vertices.Length != geometry.DynamicVertexCount) throw new ArgumentException("Dynamic mesh vertex count changed.", nameof(vertices));
        if (geometry.ExpansionIndices != null)
        {
            ExpandMeshVertices(vertices, geometry.ExpansionIndices, geometry.ExpandedVertices);
            vertices = geometry.ExpandedVertices;
        }
        BindArrayBuffer(geometry.VertexBuffer);
        fixed (MeshVertex3D* data = &BclCompat.PinReadOnly(vertices))
            gl.BufferData(GLEnum.ArrayBuffer, checked((nuint)vertices.Length * (nuint)sizeof(MeshVertex3D)), data, GLEnum.DynamicDraw);
    }

    private static void ExpandMeshVertices<T>(ReadOnlySpan<T> source, ReadOnlySpan<uint> indices, Span<T> destination)
    {
        for (int i = 0; i < indices.Length; i++) destination[i] = BclCompat.ReadAt(source,(int)BclCompat.ReadAt(indices,i));
    }

    private uint UploadMeshBuffer<T>(GLEnum target, ReadOnlySpan<T> source, GLEnum usage = GLEnum.StaticDraw) where T : unmanaged
    {
        uint buffer = gl.GenBuffer();
        try
        {
            if (target == GLEnum.ArrayBuffer) BindArrayBuffer(buffer);
            else BindElementArrayBuffer(buffer);
            fixed (T* data = &BclCompat.PinReadOnly(source))
                gl.BufferData(target, checked((nuint)source.Length * (nuint)sizeof(T)), data, usage);
            GLEnum error = gl.GetError();
            if (buffer == 0 || error != GLEnum.NoError)
                throw new InvalidOperationException($"OpenGL mesh buffer upload failed ({error}).");
            return buffer;
        }
        catch
        {
            DeleteMeshBuffer(buffer);
            throw;
        }
    }

    public void ClearDepth(float depth = 1f)
    {
        CheckMeshThread();
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        SubmitPendingDraws();
        PrepareMeshTarget();
        ApplyScissor(false, default);
        gl.DepthMask(true);
        gl.ClearDepth(depth);
        gl.Clear(ClearBufferMask.DepthBufferBit);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
        => DrawMeshCore(mesh, default, worldViewProjection, texture, tint, alphaCutoff);

    public int MaxInstancesPerDraw => RenderEffectApiVersion >= 300 ? Math.Max(1, MaxSkinJoints) : 1;
    public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
    {
        while (!worlds.IsEmpty)
        {
            int count = Math.Min(MaxInstancesPerDraw, worlds.Length);
            if (count == 1) DrawMesh(mesh, BclCompat.ReadAt(worlds,0) * viewProjection, texture, tint, alphaCutoff);
            else DrawMeshCore(mesh, default, viewProjection, texture, tint, alphaCutoff, worlds[..count]);
            worlds = worlds[count..];
        }
    }
    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image? texture, Vector4 tint, float alphaCutoff = 0f)
    {
        if (palette.IsEmpty) throw new ArgumentException("Expected a joint palette.", nameof(palette));
        DrawMeshCore(mesh, palette, worldViewProjection, texture, tint, alphaCutoff);
    }

    private void DrawMeshCore(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image texture, Vector4 tint, float alphaCutoff, ReadOnlySpan<Matrix4x4> instances = default)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Driver != this)
            throw new ArgumentException("Mesh belongs to a different OpenGL device.", nameof(mesh));
        BclCompat.ThrowIfDisposed(geometry.VertexBuffer == 0, geometry);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));

        texture ??= whitePixel;
        BclCompat.ThrowIfDisposed(texture.IsDisposed, texture);
        OpenGLTexture source = GetTexture(texture);
        if (source.Owner != this) throw new ArgumentException("Texture belongs to another OpenGL device.", nameof(texture));
        if (!IsScreenTarget && GetTexture(currentContext.Image) == source)
            throw new ArgumentException("Cannot sample the active render target.", nameof(texture));

        SubmitPendingDraws();
        PrepareMeshTarget();
        ApplyScissor(false, default);
        MeshProgram program = !instances.IsEmpty ? (instanceProgram ??= CreateMeshProgram(false, true)) : palette.IsEmpty ? staticMeshProgram : skinMeshProgram;
        UseProgram(program.Handle);
        if (boundMesh == null)
        {
            gl.Enable(EnableCap.DepthTest);
            gl.EnableVertexAttribArray(5);
        }
        bool blended = alphaCutoff == MeshMaterial3D.Blended;
        gl.DepthMask(!blended);
        if (blended)
        {
            gl.Enable(EnableCap.Blend);
            ApplyBlendMode((int)DrawMode.Normal);
        }
        else gl.Disable(EnableCap.Blend);
        if (boundMesh != geometry)
        {
            BindArrayBuffer(geometry.VertexBuffer);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, (uint)sizeof(MeshVertex3D), null);
            gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, (uint)sizeof(MeshVertex3D), (void*)24);
            gl.VertexAttribPointer(5, 3, VertexAttribPointerType.Float, false, (uint)sizeof(MeshVertex3D), (void*)12);
            gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, (uint)sizeof(MeshVertex3D), (void*)32);
            if (geometry.WeightBuffer != 0)
            {
                BindArrayBuffer(geometry.WeightBuffer);
                if (boundMesh == null || boundMesh.WeightBuffer == 0)
                {
                    gl.EnableVertexAttribArray(3);
                    gl.EnableVertexAttribArray(4);
                }
                gl.VertexAttribPointer(3, 4, VertexAttribPointerType.UnsignedShort, false, (uint)sizeof(MeshSkinWeights), null);
                gl.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, (uint)sizeof(MeshSkinWeights), (void*)8);
            }
            else if (boundMesh != null && boundMesh.WeightBuffer != 0) DisableSkinAttributes();
            boundMesh = geometry;
            appliedVertexLayoutBase = -1;
        }
        fixed (Matrix4x4* matrix = &worldViewProjection)
            gl.UniformMatrix4(program.Matrix, 1, false, (float*)matrix);
        var matrices = instances.IsEmpty ? palette : instances;
        if (!matrices.IsEmpty)
            fixed (Matrix4x4* bones = &BclCompat.PinReadOnly(matrices))
                gl.UniformMatrix4(program.Bones, (uint)matrices.Length, false, (float*)bones);
        gl.Uniform4(program.Tint, tint.X, tint.Y, tint.Z, tint.W);
        gl.Uniform1(program.Cutoff, alphaCutoff);
        TextureRegion region = GetTextureRegion(texture, source);
        float offsetY = source.IsRenderTarget ? 1 - region.OffsetY : region.OffsetY;
        float scaleY = source.IsRenderTarget ? -region.ScaleY : region.ScaleY;
        gl.Uniform4(program.UvRegion, region.OffsetX, offsetY, region.ScaleX, scaleY);
        bool hardwareRepeat = region.ScaleX == 1 && region.ScaleY == 1 &&
            (!isOpenGLES || RenderEffectApiVersion >= 300 ||
            (BclCompat.IsPow2(source.Width) && BclCompat.IsPow2(source.Height)));
        gl.Uniform2(program.RegionPixels, hardwareRepeat ? 0 : region.ScaleX * source.Width, region.ScaleY * source.Height);
        BindTexture2D(source.TextureId);
        if (hardwareRepeat) SetMeshWrap((int)GLEnum.Repeat);
        if (source.MinFilter != (int)GLEnum.Linear)
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);

        if (geometry.IndexBuffer == 0) gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)geometry.Count);
        else
        {
            BindElementArrayBuffer(geometry.IndexBuffer);
            if (instances.IsEmpty) gl.DrawElements(PrimitiveType.Triangles, (uint)geometry.Count, geometry.IndexType, null);
            else gl.DrawElementsInstanced(PrimitiveType.Triangles, (uint)geometry.Count, geometry.IndexType, (uint)instances.Length);
        }

        RenderDevice.Recorder?.RecordDraw((long)geometry.Count / 3 * Math.Max(1, instances.Length), source);
        if (hardwareRepeat) SetMeshWrap((int)GLEnum.ClampToEdge);
        if (source.MinFilter != (int)GLEnum.Linear)
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, source.MinFilter);
    }

    private void SetMeshWrap(int wrap)
    {
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, wrap);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, wrap);
    }

    private void EndMeshDrawing()
    {
        if (boundMesh == null) return;
        if (boundMesh.WeightBuffer != 0) DisableSkinAttributes();
        boundMesh = null;
        gl.DepthMask(true);
        gl.DisableVertexAttribArray(5);
        gl.Disable(EnableCap.DepthTest);
        gl.Enable(EnableCap.Blend);
        ApplyVertexLayout(0);
    }

    private void DisableSkinAttributes()
    {
        gl.DisableVertexAttribArray(3);
        gl.DisableVertexAttribArray(4);
    }

    private void PrepareMeshTarget()
    {
        if (IsScreenTarget)
        {
            BindFramebuffer(DefaultFramebuffer);
            SetViewport(BackBufferWidth, BackBufferHeight);
            return;
        }

        OpenGLTexture target = GetTexture(currentContext.Image);
        BindFramebuffer(target.DrawFramebuffer);
        this.multisampleDirty |= this.multisampleTarget != null;
        if (target.DepthBufferId != 0) return;

        uint buffer = gl.GenRenderbuffer();
        gl.BindRenderbuffer(buffer);
        var format = SupportsDepth24 ? GLEnum.DepthComponent24 : GLEnum.DepthComponent16;
        gl.AllocateDepth(format, target.Width, target.Height);
        gl.AttachDepth(buffer);
        gl.BindRenderbuffer(0);
        if (buffer == 0 || gl.CheckFramebufferStatus(GLEnum.Framebuffer) != GLEnum.FramebufferComplete)
        {
            gl.AttachDepth(0);
            gl.DeleteRenderbuffer(buffer);
            throw new InvalidOperationException("Could not attach the OpenGL depth renderbuffer.");
        }
        target.DepthBufferId = buffer;
    }

    private MeshProgram CreateMeshProgram(bool skin, bool instanced = false)
    {
        const string varyingPrecision = "#ifdef GL_FRAGMENT_PRECISION_HIGH\n#define INTERP highp\n#else\n#define INTERP mediump\n#endif\n";
        string vertexHeader = isOpenGLES ? varyingPrecision + "#define INPUT attribute\n#define OUTPUT varying INTERP\n" :
            "#version 150 core\n#define INPUT in\n#define OUTPUT out\n";
        string fragmentHeader = isOpenGLES ?
            varyingPrecision + "precision INTERP float;\n#define INPUT varying INTERP\n#define SAMPLE texture2D\n#define RESULT gl_FragColor\n" :
            "#version 150 core\n#define INPUT in\n#define SAMPLE texture\nout vec4 fragmentColor;\n#define RESULT fragmentColor\n";

        if (instanced)
        {
            if (isOpenGLES)
            {
                vertexHeader = "#version 300 es\nprecision highp float;\n#define INPUT in\n#define OUTPUT out highp\n";
                fragmentHeader = "#version 300 es\nprecision highp float;\n#define INPUT in highp\n#define SAMPLE texture\nout vec4 fragmentColor;\n#define RESULT fragmentColor\n";
            }
            vertexHeader += "#define INSTANCES " + MaxInstancesPerDraw.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n";
        }
        if (skin) vertexHeader += "#define BONES " + MaxSkinJoints.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n";
        uint vs = CompileShader(ShaderType.VertexShader, vertexHeader + """
            INPUT vec3 aPosition;
            INPUT vec2 aTexCoord;
            INPUT vec4 aColor;
            INPUT vec3 aAdditive;
            uniform mat4 uMatrix;
            OUTPUT vec2 uv;
            OUTPUT vec4 color;
            OUTPUT vec3 emission;
            #ifdef INSTANCES
            uniform mat4 uBones[INSTANCES];
            #endif
            #ifdef BONES
            INPUT vec4 aJoints;
            INPUT vec4 aWeights;
            uniform mat4 uBones[BONES];
            #endif
            void main() {
                vec4 position = vec4(aPosition, 1.0);
                #ifdef INSTANCES
                position = uBones[gl_InstanceID] * position;
                #endif
                #ifdef BONES
                vec3 skinned = (uBones[int(aJoints.x)] * position).xyz * aWeights.x;
                if (aWeights.y > 0.0) skinned += (uBones[int(aJoints.y)] * position).xyz * aWeights.y;
                if (aWeights.z > 0.0) skinned += (uBones[int(aJoints.z)] * position).xyz * aWeights.z;
                if (aWeights.w > 0.0) skinned += (uBones[int(aJoints.w)] * position).xyz * aWeights.w;
                position = vec4(skinned, 1.0);
                #endif
                vec4 clip = uMatrix * position;
                clip.z = clip.z * 2.0 - clip.w;
                gl_Position = clip;
                uv = aTexCoord;
                color = aColor;
                emission = aAdditive;
            }
            """);
        uint fs = 0;
        uint handle;
        try
        {
            fs = CompileShader(ShaderType.FragmentShader, fragmentHeader + """
                INPUT vec2 uv;
                INPUT vec4 color;
                INPUT vec3 emission;
                uniform vec4 uTint;
                uniform float uCutoff;
                uniform sampler2D uTexture;
                uniform vec4 uRegion;
                uniform vec2 uRegionPixels;
                vec4 sampleRegion(vec2 p) {
                    return SAMPLE(uTexture, uRegion.xy + uRegion.zw * p);
                }
                void main() {
                    vec4 texel;
                    if (uRegionPixels.x == 0.0) {
                        texel = sampleRegion(uv);
                    } else {
                        // Repeat within an atlas entry or an ES2 non-power-of-two texture.
                        vec2 pixel = fract(uv) * uRegionPixels - 0.5;
                        vec2 lo = (mod(floor(pixel), uRegionPixels) + 0.5) / uRegionPixels;
                        vec2 hi = (mod(floor(pixel) + 1.0, uRegionPixels) + 0.5) / uRegionPixels;
                        vec2 weight = fract(pixel);
                        texel = mix(mix(sampleRegion(lo), sampleRegion(vec2(hi.x, lo.y)), weight.x),
                                    mix(sampleRegion(vec2(lo.x, hi.y)), sampleRegion(hi), weight.x), weight.y);
                    }
                    bool prepared = uTint.a <= -1.0;
                    vec4 vertexColor = color * vec4(uTint.rgb, prepared ? -1.0 - uTint.a : uTint.a);
                    vec4 result = texel * vertexColor;
                    vec3 fog = prepared ? emission : vec3(0.0);
                    if (result.a < uCutoff) discard;
                    RESULT = uCutoff < 0.0 ? vec4(result.rgb * vertexColor.a + fog * result.a, result.a) : vec4(result.rgb + fog, 1.0);
                }
                """);
            handle = LinkProgram(vs, fs, skin ? "Skinned mesh" : "Static mesh", skin);
        }
        catch
        {
            gl.DeleteShader(vs);
            if (fs != 0) gl.DeleteShader(fs);
            throw;
        }
        return new(handle, gl.GetUniformLocation(handle, "uMatrix"), gl.GetUniformLocation(handle, "uTint"),
            gl.GetUniformLocation(handle, "uCutoff"), gl.GetUniformLocation(handle, "uRegion"),
            gl.GetUniformLocation(handle, "uRegionPixels"), skin || instanced ? gl.GetUniformLocation(handle, "uBones[0]") : -1);
    }

    private void CheckMeshThread()
    {
        if (gl.FixedFunction) throw new NotSupportedException("This OpenGL context supports 2D drawing only.");
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!host.IsRenderThread) throw new InvalidOperationException("Use the graphics thread for static meshes.");
    }

    private void DeleteMeshBuffer(uint buffer)
    {
        if (buffer == 0) return;
        gl.DeleteBuffer(buffer);
        if (appliedArrayBuffer == buffer) appliedArrayBuffer = InvalidStateObject;
        if (appliedElementArrayBuffer == buffer) appliedElementArrayBuffer = InvalidStateObject;
    }

    private void ReleaseMesh(NativeMesh mesh)
    {
        mesh.Allocation.Release();
        if (contextLost)
        {
            mesh.VertexBuffer = mesh.IndexBuffer = mesh.WeightBuffer = 0;
            return;
        }
        if (boundMesh == mesh) EndMeshDrawing();
        DeleteMeshBuffer(mesh.VertexBuffer);
        DeleteMeshBuffer(mesh.IndexBuffer);
        DeleteMeshBuffer(mesh.WeightBuffer);
        mesh.VertexBuffer = mesh.IndexBuffer = mesh.WeightBuffer = 0;
    }

    private void DisposeMeshes()
    {
        foreach (NativeMesh mesh in meshes) ReleaseMesh(mesh);
        meshes.Clear();
        if (contextLost) return;
        if (staticMeshProgram != null) gl.DeleteProgram(staticMeshProgram.Handle);
        if (skinMeshProgram != null) gl.DeleteProgram(skinMeshProgram.Handle);
        if (instanceProgram != null) gl.DeleteProgram(instanceProgram.Handle);
    }

    private sealed class NativeMesh(OpenGLGraphicsDriver driver, int count, int dynamicVertexCount, int jointCount) : IStaticMesh
    {
        internal GraphicsMemory.BufferAllocation Allocation;
        public OpenGLGraphicsDriver Driver => driver;
        public int Count => count;
        public int DynamicVertexCount => dynamicVertexCount;
        public int JointCount => jointCount;
        public uint[] ExpansionIndices;
        public MeshVertex3D[] ExpandedVertices;
        public uint VertexBuffer, IndexBuffer, WeightBuffer;
        public DrawElementsType IndexType;

        public void Dispose()
        {
            if (VertexBuffer == 0) return;
            if (!driver.host.IsRenderThread)
            {
                driver.InvokeOnRenderThread(Dispose);
                return;
            }
            driver.meshes.Remove(this);
            driver.ReleaseMesh(this);
        }
    }
}
