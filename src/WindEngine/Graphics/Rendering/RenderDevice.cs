using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Rendering
{
#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    internal struct ColorTargetIds
    {
        private int element0, element1, element2, element3, element4, element5, element6, element7;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 8);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 8);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(8)]
    internal struct ColorTargetIds
    {
        private int first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<int> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<int> AsReadOnlySpan() => this;
    }
#endif
#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    internal struct ShaderTextureIds
    {
        private int element0, element1, element2, element3, element4, element5, element6, element7;
        private int element8, element9, element10, element11, element12, element13, element14, element15;
        private int element16, element17, element18, element19, element20, element21, element22, element23;
        private int element24, element25, element26, element27, element28, element29, element30, element31;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 32);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 32);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(32)]
    internal struct ShaderTextureIds
    {
        private int first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<int> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<int> AsReadOnlySpan() => this;
    }
#endif

    public abstract class RenderDevice
    {
        private RenderTargetBinding currentContext = RenderTargetBinding.Screen;
        private readonly Stack<RenderEffectDeviceState> renderEffectStateStack = new();
        private readonly ConditionalWeakTable<RenderEffectDefinition, RenderEffect> renderEffects = new();
        private RenderEffectPass activeRenderEffectPass;
        private RenderEffectParameterBlock activeRenderEffectParameters;
        private ulong appliedParameterVersion;
        private RenderTargetBinding activeRenderEffectContext;
        protected Image? CurrentImage => this.currentContext.Image;
        internal GraphicsMemory Memory { get; } = new();
        /// <summary>Null until a render context is attached and after it is disposed.</summary>
        public RenderContext? Context { get; internal set; }

        internal RenderContext RequireContext() =>
            Context ?? throw new InvalidOperationException("The graphics device has no active render context.");
        public virtual bool SupportsRenderEffects => false;
        public virtual string RenderEffectBackend => string.Empty;
        public virtual uint RenderEffectApiVersion => 0;
        internal RenderEffectPrograms Programs { get; } = new();
        // Float-only shader targets keep numeric registers. Native targets receive exact int32 bits.
        internal virtual bool UsesNativeIntegerConstants => false;
        protected virtual int RenderEffectTextureSlotCount => RenderEffectPass.DefaultTextureSlotCount;

        public RenderTargetBinding CurrentTargets => currentContext;
        internal Diagnostics.RuntimeDiagnostics? Recorder { get; set; }

        public void BindTargets(RenderTargetBinding targets)
        {
            var resolved = Context?.ResolveFrameTarget(targets) ?? targets;
            resolved.Validate(this);
            // Do not publish a new binding until the previous batch has been submitted.
            OnBindTargets(resolved);
            if (Recorder != null && currentContext != resolved) Recorder.TargetChanged();
            currentContext = resolved;
        }

        protected virtual void OnBindTargets(RenderTargetBinding targets) { }

        // Geometry adapters submit into the actual device's current attachments.
        internal virtual RenderDevice SampleOwner => this;

        protected void ValidateSample(Image? image)
        {
            if (image == null) return;
            BclCompat.ThrowIfDisposed(image.IsDisposed, image);
            RenderDevice owner = SampleOwner;
            if (image.GetRenderSource() is not DeviceImage source || !ReferenceEquals(source.GraphicsDriver.RenderDevice, owner))
                throw new ArgumentException("Expected a texture from this device.", nameof(image));
            if (source.HasLock || owner.CurrentTargets.ContainsTarget(source))
                throw new InvalidOperationException("Cannot sample a locked texture or an active attachment.");
        }

        public virtual void PushState()
        {
            this.renderEffectStateStack.Push(new RenderEffectDeviceState(this.activeRenderEffectPass, this.activeRenderEffectParameters, this.activeRenderEffectContext));
        }

        public virtual void PopState()
        {
            if (this.renderEffectStateStack.Count > 0)
            {
                RenderEffectDeviceState state = this.renderEffectStateStack.Pop();
                this.activeRenderEffectPass = state.Pass;
                this.activeRenderEffectParameters = state.Parameters;
                this.activeRenderEffectContext = state.Context;
                ApplyRenderEffectState();
            }
        }

        public RenderEffect GetEffect(RenderEffectDefinition definition)
        {
            BclCompat.ThrowIfNull(definition);
            BclCompat.ThrowIfDisposed(definition.IsDisposed, definition);
            if (definition.WindFx == null)
            {
                throw new InvalidOperationException("The render effect definition has not been loaded.");
            }

            if (this.renderEffects.TryGetValue(definition, out RenderEffect effect))
            {
                return effect;
            }

            effect = CreateRenderEffect(definition);
            this.renderEffects.Add(definition, effect);
            return effect;
        }

        protected virtual RenderEffect CreateRenderEffect(RenderEffectDefinition definition)
        {
            return new WindFxRenderEffect(this, definition);
        }

        protected virtual int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            if (!SupportsRenderEffects || !MatchesRenderEffectBackend(shader.Backend, RenderEffectBackend) || !MatchesRenderEffectApiVersion(shader))
            {
                return -1;
            }

            return shader.Stage == stage ? 200 : -1;
        }

        protected virtual RenderEffectPass CreateRenderEffectPass(WindFxPass definition, WindFxShader? vertexShader, WindFxShader? pixelShader)
        {
            if (vertexShader == null && pixelShader == null)
            {
                return new FixedFunctionRenderEffectPass(definition);
            }

            if (vertexShader != null && pixelShader != null)
            {
                return new DeviceRenderEffectPass(definition, vertexShader, pixelShader, RenderEffectTextureSlotCount);
            }

            return new UnsupportedRenderEffectPass(definition, vertexShader, pixelShader);
        }

        protected virtual int GetParameterBySemantic(uint semantic, Span<float> destination)
        {
            return 0;
        }

        internal virtual RenderEffectPass CompileRenderEffectPass(RenderEffectDefinition effect, WindFxTechnique technique, WindFxPass definition)
        {
            WindFxShader vertexShader = null, pixelShader = null;
            int vertexScore = -1, pixelScore = -1;
            bool hasVertex = false, hasFragment = false;
            foreach (WindFxShader shader in definition.Shaders)
            {
                if (shader.Stage == WindFxShaderStage.Compute)
                    return new UnsupportedRenderEffectPass(definition, null, null);

                int score = ScoreRenderEffectShader(shader, shader.Stage);
                if (shader.Stage == WindFxShaderStage.Vertex)
                {
                    hasVertex = true;
                    if (score > vertexScore) { vertexShader = shader; vertexScore = score; }
                }
                else
                {
                    hasFragment = true;
                    if (score > pixelScore) { pixelShader = shader; pixelScore = score; }
                }
            }
            if ((hasVertex && vertexShader == null) || (hasFragment && pixelShader == null))
                return new UnsupportedRenderEffectPass(definition, vertexShader, pixelShader);

            return CreateRenderEffectPass(definition, vertexShader, pixelShader) ?? new UnsupportedRenderEffectPass(definition, vertexShader, pixelShader);
        }

        internal int GetRenderEffectParameterBySemantic(uint semantic, Span<float> destination)
        {
            return GetParameterBySemantic(semantic, destination);
        }

        internal void ReleaseRenderEffect(RenderEffectDefinition definition, RenderEffect effect)
        {
            if (this.renderEffects.TryGetValue(definition, out RenderEffect cached) && ReferenceEquals(cached, effect))
            {
                this.renderEffects.Remove(definition);
            }
        }

        // Program-only backends can validate native creation before Begin publishes
        // the pass count. Pipeline state depending on a later draw remains lazy.
        internal virtual bool PrepareRenderEffectProgram(RenderEffectPass pass) => true;

        // Pipeline backends can additionally validate the current attachments and
        // sample count. A negative result here is local to the current run.
        internal virtual bool CanBindRenderEffectPass(RenderEffectPass pass) => true;

        protected internal virtual void BeginRenderEffectPass(RenderEffectPass pass, RenderEffectParameterBlock parameters)
        {
            foreach (var texture in pass.TextureSlots) ValidateSample(texture);
            this.activeRenderEffectPass = pass;
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = this.currentContext;
            ApplyRenderEffectState();
        }

        private void ApplyRenderEffectState()
        {
            RenderEffectParameterSnapshot snapshot = default;
            activeRenderEffectParameters?.CreateSnapshot(out snapshot);
            OnRenderEffectStateChanged(activeRenderEffectPass, snapshot, activeRenderEffectContext);
            appliedParameterVersion = activeRenderEffectParameters?.Version ?? 0;
        }

        protected internal virtual void UpdateRenderEffectPassParameters(RenderEffectPass pass, RenderEffectParameterBlock parameters)
        {
            if (ReferenceEquals(this.activeRenderEffectPass, pass))
            {
                // A previously valid texture can be locked or disposed between identical writes.
                foreach (var texture in pass.TextureSlots) ValidateSample(texture);
                if (ReferenceEquals(activeRenderEffectParameters, parameters) && appliedParameterVersion == parameters.Version) return;
                this.activeRenderEffectParameters = parameters;
                ApplyRenderEffectState();
            }
        }

        protected internal virtual void EndRenderEffectPass(RenderEffectPass pass)
        {
            if (ReferenceEquals(this.activeRenderEffectPass, pass))
            {
                RenderTargetBinding context = this.activeRenderEffectContext;
                this.activeRenderEffectPass = null;
                this.activeRenderEffectParameters = null;
                this.activeRenderEffectContext = default;
                OnRenderEffectStateChanged(null, default, context);
            }
        }

        protected virtual void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
        }

        internal static bool MatchesRenderEffectBackend(string backend, string expected)
        {
            if (string.IsNullOrWhiteSpace(backend) || backend == "*")
            {
                return true;
            }

            int start = 0;
            for (int i = 0; i <= backend.Length; i++)
            {
                if (i < backend.Length && backend[i] is not (',' or ';' or '|')) continue;
                int end = i;
                while (start < end && char.IsWhiteSpace(backend[start])) start++;
                while (end > start && char.IsWhiteSpace(backend[end - 1])) end--;
                int length = end - start;
                if ((length == 1 && backend[start] == '*') ||
                    (length != 0 && length == expected?.Length &&
                     string.Compare(backend, start, expected, 0, length, StringComparison.OrdinalIgnoreCase) == 0))
                    return true;
                start = i + 1;
            }

            return false;
        }

        internal bool MatchesRenderEffectApiVersion(WindFxShader shader)
        {
            return (shader.MinimumApiVersion == 0 || RenderEffectApiVersion >= shader.MinimumApiVersion) && (shader.MaximumApiVersion == 0 || RenderEffectApiVersion <= shader.MaximumApiVersion);
        }

        public abstract void Clear(Color color);
        public abstract void ClearRect(Rect rect);
        public abstract void FillRect(Rect rect, Color color, int drawMode);
        /// <summary>Draws a one-pixel outline inside the bounds of <paramref name="rect"/>.</summary>
        public virtual void DrawRect(Rect rect, Color color, int drawMode)
        {
            if (rect.IsEmpty())
                return;

            if (rect.Width <= 2 || rect.Height <= 2)
            {
                FillRect(rect, color, drawMode);
                return;
            }

            FillRect(new Rect(rect.X, rect.Y, rect.Width, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + rect.Height - 1, rect.Width, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + 1, 1, rect.Height - 2), color, drawMode);
            FillRect(new Rect(rect.X + rect.Width - 1, rect.Y + 1, 1, rect.Height - 2), color, drawMode);
        }
        public abstract void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias);
        public abstract void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode);
        public abstract void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode);

        public void BltF(Image image, float x, float y, Rect srcRect, FRect clipRect, Color color, int drawMode)
        {
            BltStretched(image, new FRect(x, y, srcRect.Width, srcRect.Height), srcRect, clipRect, color, drawMode, false, false);
        }

        public virtual void BltStretched(Image image, FRect destRect, Rect srcRect, FRect clipRect, Color color, int drawMode, bool fastStretch, bool mirror)
        {
            if (image == null || srcRect.IsEmpty() || destRect.Width == 0 || destRect.Height == 0 || clipRect.IsEmpty())
            {
                return;
            }

            ValidateSample(image);
            // Opposite corners cover both extents of an axis-aligned quad, even with negative scale.
            // Test the same float coordinates that MakeQuad will submit.
            int first = GeometryClipper.GetOutcode((float)destRect.X, (float)destRect.Y, clipRect);
            int last = GeometryClipper.GetOutcode((float)(destRect.X + destRect.Width), (float)(destRect.Y + destRect.Height), clipRect);
            if ((first & last) != 0 || first == GeometryClipper.InvalidOutcode || last == GeometryClipper.InvalidOutcode) return;

            Span<TriVertex> quad = stackalloc TriVertex[4];
            MakeQuad(image, destRect, srcRect, mirror, quad);
            if ((first | last) == 0)
                SubmitTexturedQuad(image, quad, color, drawMode, 0, 0, true);
            else
                ClipQuad(image, quad, clipRect, color, drawMode, true);
        }

        public void BltRotated(Image image, float x, float y, Rect srcRect, FRect clipRect, Color color, int drawMode, double rotation, float rotationCenterX, float rotationCenterY)
        {
            Transform2D matrix = Transform2D.Identity;
            matrix.RotateRad((float)rotation);
            matrix.Translate(x, y);
            BltTransformedQuad(image, srcRect, clipRect, color, drawMode, matrix, new Vector2(rotationCenterX, rotationCenterY), true);
        }

        public void BltMatrix(Image image, float x, float y, ref Transform2D matrix, FRect clipRect, Color color, int drawMode, Rect srcRect, bool blend)
        {
            Transform2D transform = matrix;
            transform.Translate(x, y);
            BltTransformedQuad(image, srcRect, clipRect, color, drawMode, transform, new Vector2(srcRect.Width * 0.5f, srcRect.Height * 0.5f), blend);
        }

        private void BltTransformedQuad(Image image, Rect source, FRect clip, Color color, int drawMode, Transform2D transform, Vector2 center, bool blend)
        {
            if (image == null || source.IsEmpty() || clip.IsEmpty())
            {
                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            MakeQuad(image, new FRect(0, 0, source.Width, source.Height), source, false, quad);
            for (int i = 0; i < 4; i++)
            {
                Vector2 position = transform.Transform(new Vector2(quad[i].X - center.X, quad[i].Y - center.Y));
                quad[i].X = position.X;
                quad[i].Y = position.Y;
            }

            BltTexturedQuad(image, quad, clip, color, drawMode, 0, 0, blend);
        }

        private static void MakeQuad(Image image, FRect destination, Rect source, bool mirror, Span<TriVertex> quad)
        {
            float u0 = (source.X + (mirror ? source.Width : 0)) / (float)image.GetWidth();
            float u1 = (source.X + (mirror ? 0 : source.Width)) / (float)image.GetWidth();
            float v0 = source.Y / (float)image.GetHeight();
            float v1 = (source.Y + source.Height) / (float)image.GetHeight();
            quad[0] = new TriVertex((float)destination.X, (float)destination.Y, u0, v0);
            quad[1] = new TriVertex((float)(destination.X + destination.Width), (float)destination.Y, u1, v0);
            quad[2] = new TriVertex((float)destination.X, (float)(destination.Y + destination.Height), u0, v1);
            quad[3] = new TriVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), u1, v1);
        }

        public void BltTexturedQuad(Image texture, Span<TriVertex> vertices, FRect clipRect, Color color, int drawMode, float tx, float ty, bool blend)
        {
            ValidateSample(texture);
            if (vertices.Length < 4 || clipRect.IsEmpty())
            {
                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            int combined = 0;
            int common = 15;
            for (int i = 0; i < 4; i++)
            {
                quad[i] = vertices[i];
                quad[i].X += tx;
                quad[i].Y += ty;
                int code = GeometryClipper.GetOutcode(quad[i].X, quad[i].Y, clipRect);
                combined |= code;
                common &= code;
            }

            if (common != 0)
            {
                return;
            }

            if (combined == 0)
            {
                SubmitTexturedQuad(texture, quad, color, drawMode, 0, 0, blend);
                return;
            }

            ClipQuad(texture, quad, clipRect, color, drawMode, blend);
        }

        private void ClipQuad(Image texture, ReadOnlySpan<TriVertex> quad, FRect clipRect, Color color, int drawMode, bool blend)
        {
            Span<TriangleVertices> triangles = stackalloc TriangleVertices[2];
            triangles[0][0] = quad[0];
            triangles[0][1] = quad[1];
            triangles[0][2] = quad[2];
            triangles[1][0] = quad[1];
            triangles[1][1] = quad[3];
            triangles[1][2] = quad[2];
            if (texture != null && activeRenderEffectPass == null &&
                TrySubmitScissoredQuad(texture, triangles, clipRect, color, drawMode, blend)) return;
            ClipTriangles(texture, triangles, 2, clipRect, color, drawMode, 0, 0, blend);
        }

        protected virtual bool TrySubmitScissoredQuad(Image texture, Span<TriangleVertices> triangles, FRect clip, Color color, int drawMode, bool blend) => false;

        public void BltTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles, FRect clipRect, Color color, int drawMode, float tx, float ty, bool blend)
        {
            ValidateSample(texture);
            ClipTriangles(texture, vertices, numTriangles, clipRect, color, drawMode, tx, ty, blend);
        }

        private void ClipTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles, FRect clip, Color color, int drawMode, float tx, float ty, bool blend)
        {
            int triangleCount = Math.Min(numTriangles, vertices.Length);
            if (triangleCount <= 0 || clip.IsEmpty())
            {
                return;
            }

            const int maxBatchSize = 128;
            const int maxOutputPerTriangle = GeometryClipper.MaxTriangleVertices - 2;
            int batchSize = triangleCount <= maxBatchSize / maxOutputPerTriangle
                ? triangleCount * maxOutputPerTriangle
                : maxBatchSize;
            Span<TriangleVertices> batch = stackalloc TriangleVertices[batchSize];
            Span<TriVertex> triangle = stackalloc TriVertex[3];
            Span<TriVertex> polygon = stackalloc TriVertex[GeometryClipper.MaxTriangleVertices];
            int count = 0;
            uint defaultColor = ((uint)Math.Clamp(color.Alpha, 0, 255) << 24) | ((uint)Math.Clamp(color.Red, 0, 255) << 16) | ((uint)Math.Clamp(color.Green, 0, 255) << 8) | (uint)Math.Clamp(color.Blue, 0, 255);
            if (defaultColor == 0)
            {
                defaultColor = 1;
            }

            for (int i = 0; i < triangleCount; i++)
            {
                int combined = 0;
                int common = 15;
                for (int j = 0; j < 3; j++)
                {
                    triangle[j] = vertices[i][j];
                    triangle[j].X += tx;
                    triangle[j].Y += ty;
                    if (triangle[j].Color == 0)
                    {
                        triangle[j].Color = defaultColor;
                    }

                    int code = GeometryClipper.GetOutcode(triangle[j].X, triangle[j].Y, clip);
                    combined |= code;
                    common &= code;
                }

                if (common != 0)
                {
                    continue;
                }

                if (count + maxOutputPerTriangle > batch.Length)
                {
                    SubmitBatch(texture, batch[..count], color, drawMode, blend);
                    count = 0;
                }

                if (combined == 0)
                {
                    triangle.CopyTo(batch[count++].AsSpan());
                    continue;
                }

                int polygonCount = GeometryClipper.ClipTriangle(triangle, clip, polygon);
                for (int j = 1; j + 1 < polygonCount; j++)
                {
                    batch[count][0] = polygon[0];
                    batch[count][1] = polygon[j];
                    batch[count][2] = polygon[j + 1];
                    count++;
                }
            }

            if (count > 0)
            {
                SubmitBatch(texture, batch[..count], color, drawMode, blend);
            }
        }

        internal void SubmitBatch(Image texture, Span<TriangleVertices> vertices, Color color, int drawMode, bool blend)
        {
            SubmitTriangles(texture, vertices, vertices.Length, color, drawMode, 0, 0, blend);
        }

        // Native batches use normalized texture coordinates. Web batches also account for
        // the attachment orientation when they emit their vertices.
        protected static void MapTextureCoordinates(Image? texture, Span<TriVertex> vertices)
        {
            if (texture == null) return;
            float width = texture.PixelWidth, height = texture.PixelHeight;
            int x = texture.TextureX, y = texture.TextureY;
            int textureWidth = texture.TextureWidth, textureHeight = texture.TextureHeight;
            foreach (ref var vertex in vertices)
            {
                vertex.U = (vertex.U * width + x) / textureWidth;
                vertex.V = (vertex.V * height + y) / textureHeight;
            }
        }

        protected abstract void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend);

        protected virtual void SubmitTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend)
        {
            Span<TriangleVertices> triangles = stackalloc TriangleVertices[2];
            triangles[0][0] = vertices[0];
            triangles[0][1] = vertices[1];
            triangles[0][2] = vertices[2];
            triangles[1][0] = vertices[1];
            triangles[1][1] = vertices[3];
            triangles[1][2] = vertices[2];
            SubmitTriangles(texture, triangles, 2, color, drawMode, tx, ty, blend);
        }

        public void FillRect(FRect rect, Color color, int drawMode)
        {
            if (rect.IsEmpty() || color.Alpha == 0)
            {
                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            quad[0] = new TriVertex((float)rect.X, (float)rect.Y);
            quad[1] = new TriVertex((float)(rect.X + rect.Width), (float)rect.Y);
            quad[2] = new TriVertex((float)rect.X, (float)(rect.Y + rect.Height));
            quad[3] = new TriVertex((float)(rect.X + rect.Width), (float)(rect.Y + rect.Height));
            SubmitTexturedQuad(null, quad, color, drawMode, 0, 0, true);
        }

        // ClearRect is a framebuffer sample operation, unlike drawing geometry.
        public void ClearRect(FRect rect)
        {
            ClearRect(PixelBounds(rect));
        }

        internal static Rect PixelBounds(FRect rect)
        {
            int left = (int)Math.Ceiling(rect.X - 0.5);
            int top = (int)Math.Ceiling(rect.Y - 0.5);
            return new Rect(left, top, Math.Max(0, (int)Math.Ceiling(rect.X + rect.Width - 0.5) - left), Math.Max(0, (int)Math.Ceiling(rect.Y + rect.Height - 0.5) - top));
        }

        private readonly record struct RenderEffectDeviceState(RenderEffectPass Pass, RenderEffectParameterBlock Parameters, RenderTargetBinding Context);
    }

    internal sealed class FixedFunctionRenderEffectPass : RenderEffectPass
    {
        public FixedFunctionRenderEffectPass(WindFxPass definition) : base(definition, null, null)
        {
        }

        public override bool IsValid => true;

        protected override void OnBegin(RenderDevice device, RenderTargetBinding context, RenderEffectParameterBlock parameters)
        {
        }
    }

    internal sealed class DeviceRenderEffectPass : RenderEffectPass
    {
        private RenderDevice activeDevice;
        // The host may own the compiled GPU program (e.g. a Unity Shader).
        internal override bool UsesVertexShader => true;
        internal override bool UsesPixelShader => true;
        public DeviceRenderEffectPass(WindFxPass definition, WindFxShader vertexShader, WindFxShader pixelShader, int textureSlotCount)
            : base(definition, vertexShader, pixelShader, textureSlotCount)
        {
        }

        public override bool IsValid => true;

        protected override void OnBegin(RenderDevice device, RenderTargetBinding context, RenderEffectParameterBlock parameters)
        {
            this.activeDevice = device;
            device.BeginRenderEffectPass(this, parameters);
        }

        protected override void OnUpdateParameters(RenderEffectParameterBlock parameters)
        {
            this.activeDevice?.UpdateRenderEffectPassParameters(this, parameters);
        }

        protected override void OnEnd(RenderDevice device, RenderTargetBinding context)
        {
            try
            {
                device.EndRenderEffectPass(this);
            }
            finally
            {
                this.activeDevice = null;
            }
        }
    }

    internal sealed class UnsupportedRenderEffectPass : RenderEffectPass
    {
        public UnsupportedRenderEffectPass(WindFxPass definition, WindFxShader vertexShader, WindFxShader pixelShader) : base(definition, vertexShader, pixelShader)
        {
        }

        public override bool IsValid => false;

        protected override void OnBegin(RenderDevice device, RenderTargetBinding context, RenderEffectParameterBlock parameters)
        {
            throw new NotSupportedException($"Render effect pass '{Definition.Name}' has no shader variant for backend '{device.RenderEffectBackend}'.");
        }
    }

    public sealed class NullRenderDevice : RenderDevice
    {
        public override void Clear(Color color)
        {
        }

        public override void ClearRect(Rect rect)
        {
        }

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
        }

        public override void DrawRect(Rect rect, Color color, int drawMode)
        {
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
        }

        public override void BltStretched(Image image, FRect destRect, Rect srcRect, FRect clipRect, Color color, int drawMode, bool fastStretch, bool mirror)
        {
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
        }
    }
}
