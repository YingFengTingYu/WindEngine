using SDL;
using static SDL.SDL3;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.SDLGPU
{
    internal unsafe sealed class SdlGpuRenderDevice(SdlGpuGraphicsDriver driver) : TriangleBatchRenderDevice, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal readonly record struct Vertex(float X, float Y, float U, float V, uint Color);

        private readonly record struct Batch(int Start, int Mode, SDL_GPUTextureSamplerBinding Texture);
        private readonly Vertex[] vertices = new Vertex[16384];
        private readonly List<Batch> batches = [];
        private int count;
        private SDL_GPUBuffer* vertexBuffer;
        private Transform2D? transform;
        private ulong transformVersion;
        private RenderEffectPass effect;
        private RenderEffectParameterSnapshot constants;
        private Image[] slots = [];

        public override bool SupportsRenderEffects => true;
        internal override bool UsesNativeIntegerConstants => true;
        public override string RenderEffectBackend => "sdlgpu";
        public override uint RenderEffectApiVersion => 100;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            if (shader.Stage != stage || !MatchesRenderEffectApiVersion(shader)) return -1;
            if (driver.Shaders.Matches(shader)) return 300;
            return MatchesRenderEffectBackend(shader.Backend, "vulkan") && shader.CodeKind == WindFxShaderCodeKind.Binary &&
                shader.Format.Equals("spirv", StringComparison.OrdinalIgnoreCase) ? 200 : -1;
        }

        internal void Begin(Transform2D? camera)
        {
            transform = camera;
            transformVersion = Context.TransformStackVersion;
        }

        protected override void OnBindTargets(RenderTargetBinding targets)
        {
            // DrawingContext binds on every draw. Queued vertices already include the camera transform.
            if (targets != CurrentTargets) Flush();
            if (Context != null)
            {
                Begin(Context.GetTargetCamera(targets));
            }
        }

        internal override bool CanBindRenderEffectPass(RenderEffectPass pass)
        {
            try { return driver.Pipeline(SdlGpuLayout.Batch, (int)DrawMode.Normal, pass) != null; }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or NotSupportedException)
            {
                Debug.Log(DebugType.Warn, $"[SDL GPU] Cannot create pass '{pass.Definition.Name}': {error.Message}");
                return false;
            }
        }

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            Flush();
            effect = pass?.PixelShader == null ? null : pass;
            constants = parameters;
            slots = effect?.TextureSlots ?? [];
        }

        public override void Clear(Color color)
        {
            Flush();
            float alpha = Math.Clamp(color.Alpha, 0, 255) / 255f;
            SDL_FColor value = new() { r = color.Red * alpha / 255, g = color.Green * alpha / 255, b = color.Blue * alpha / 255, a = alpha };
            SDL_EndGPURenderPass(driver.BeginPass(value));
        }

        public override void ClearRect(Rect rect)
        {
            rect = Context.MapClip(CurrentTargets, rect, Context.CurrentTransform);
            if (rect.IsEmpty())
            {
                return;
            }

            Flush();
            RenderEffectPass saved = effect;
            Image[] savedSlots = slots;
            RenderTargetBinding targets = CurrentTargets;
            effect = null;
            slots = [];
            try
            {
                // The built-in fragment shader writes only color attachment zero.
                for (int i = 0; i < targets.TargetCount; i++)
                {
                    if (targets.TargetCount > 1)
                    {
                        BindTargets(new RenderTargetBinding(targets.GetTarget(i)));
                    }

                    base.ClearRect(rect);
                    Flush();
                }
            }
            finally
            {
                effect = saved;
                slots = savedSlots;
                if (targets.TargetCount > 1)
                {
                    BindTargets(targets);
                }
            }
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> triangles, int numTriangles, Color color,
            int drawMode, float tx, float ty, bool blend)
        {
            Span<TriVertex> input = MemoryMarshal.Cast<TriangleVertices, TriVertex>(triangles[..numTriangles]);
            if (input.IsEmpty)
            {
                return;
            }

            if (count + input.Length > vertices.Length)
            {
                Flush();
            }

            if (Context.TransformStackVersion != transformVersion)
            {
                Begin(Context.GetTargetCamera(CurrentTargets));
            }

            MapTextureCoordinates(texture, input);
            bool additive = drawMode == (int)DrawMode.Additive;
            int mode = additive ? (int)DrawMode.Normal : drawMode;
            SDL_GPUTextureSamplerBinding source = driver.Sample(texture);
            if (batches.Count == 0 || batches[^1].Mode != mode || batches[^1].Texture.texture != source.texture)
            {
                batches.Add(new(count, mode, source));
            }

            RenderTargetTransform projection = (drawMode == Replace ? RenderTargetTransform.Identity :
                Context.GetTargetTransform(CurrentTargets) ?? RenderTargetTransform.Identity)
                .ToClipSpace(driver.ViewportWidth, driver.ViewportHeight, flipY: true);
            uint fallback = Pack(color.Red, color.Green, color.Blue, color.Alpha, additive);
            foreach (ref readonly TriVertex vertex in input)
            {
                float x = vertex.X + tx, y = vertex.Y + ty;
                if (drawMode != Replace && transform is { } camera)
                {
                    Vector2 p = camera.Transform(new Vector2(x, y));
                    x = p.X;
                    y = p.Y;
                }
                projection.Apply(ref x, ref y);
                uint argb = vertex.Color;
                uint rgba = argb == 0 ? fallback : Pack((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24), additive);
                vertices[count++] = new(x, y, vertex.U, vertex.V, rgba);
            }
        }

        private static uint Pack(int r, int g, int b, int a, bool additive)
        {
            a = Math.Clamp(a, 0, 255);
            int Channel(int value) => (Math.Clamp(value, 0, 255) * a + 127) / 255;
            return (uint)(Channel(r) | Channel(g) << 8 | Channel(b) << 16 | (additive ? 0 : a << 24));
        }

        internal void Flush()
        {
            if (Programs.TakeRetired()) driver.CollectEffectPrograms();
            if (count == 0)
            {
                return;
            }

            int length = count;
            count = 0;
            try
            {
                if (vertexBuffer == null)
                {
                    vertexBuffer = driver.CreateBuffer(SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX, vertices.Length * sizeof(Vertex));
                }

                driver.UploadBuffer(vertexBuffer, MemoryMarshal.AsBytes(vertices.AsSpan(0, length)), cycle: true);
                SDL_GPUBufferBinding buffer = new() { buffer = vertexBuffer };
                var vertex = driver.Shaders.Get("Batch.vert", effect?.Program, true);
                var fragment = driver.Shaders.Get("Batch.frag", effect?.Program, false);
                SDL_GPUTextureSamplerBinding* textures = stackalloc SDL_GPUTextureSamplerBinding[fragment.Slots.Length];
                for (int i = 0; i < fragment.Slots.Length; i++)
                {
                    int slot = fragment.Slots[i];
                    textures[i] = driver.Sample(slot < slots.Length ? slots[slot] : null);
                }
                RenderEffectParameterSnapshot snapshot;
                if (vertex.Uniforms != 0)
                {
                    vertex.Pack(in constants, out snapshot);
                    SDL_PushGPUVertexUniformData(driver.Commands, 0, (nint)(&snapshot), (uint)sizeof(RenderEffectParameterSnapshot));
                }

                if (fragment.Uniforms != 0)
                {
                    fragment.Pack(in constants, out snapshot);
                    SDL_PushGPUFragmentUniformData(driver.Commands, 0, (nint)(&snapshot), (uint)sizeof(RenderEffectParameterSnapshot));
                }

                SDL_GPURenderPass* pass = driver.BeginPass();
                try
                {
                    SDL_BindGPUVertexBuffers(pass, 0, &buffer, 1);
                    for (int i = 0; i < batches.Count; i++)
                    {
                        Batch batch = batches[i];
                        int end = i + 1 < batches.Count ? batches[i + 1].Start : length;
                        SDL_BindGPUGraphicsPipeline(pass, driver.Pipeline(SdlGpuLayout.Batch, batch.Mode, effect));
                        if (fragment.Slots.Length > 0)
                        {
                            for (int j = 0; j < fragment.Slots.Length; j++)
                            {
                                int slot = fragment.Slots[j];
                                if (slot == 0 && (slots.Length == 0 || slots[0] == null))
                                {
                                    textures[j] = batch.Texture;
                                }
                            }
                            SDL_BindGPUFragmentSamplers(pass, 0, textures, (uint)fragment.Slots.Length);
                        }
                        SDL_DrawGPUPrimitives(pass, (uint)(end - batch.Start), 1, (uint)batch.Start, 0);
                    }
                }
                finally { SDL_EndGPURenderPass(pass); }
            }
            finally { batches.Clear(); }
        }

        public void Dispose()
        {
            if (vertexBuffer != null)
            {
                SDL_ReleaseGPUBuffer(driver.Device, vertexBuffer);
            }
        }
    }
}
