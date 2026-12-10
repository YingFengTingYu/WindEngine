using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine
{
    [InlineArray(8)]
    internal struct ColorTargetIds { private int first; }
    [InlineArray(32)]
    internal struct ShaderTextureIds { private int first; }

    public readonly struct HRenderContext : IEquatable<HRenderContext>
    {
        public static HRenderContext Screen { get; } = new((Image)null);
        internal static HRenderContext Output { get; } = new(null, bypassScreenMapping: true);
        private readonly bool bypassScreenMapping;

        public HRenderContext(Image image) : this(image, bypassScreenMapping: false)
        {
        }

        private HRenderContext(Image image, bool bypassScreenMapping)
        {
            Image = image;
            this.bypassScreenMapping = bypassScreenMapping;
        }

        private readonly Image[] attachments;
        internal HRenderContext(Image[] targets)
        {
            Image = targets[0];
            attachments = targets;
        }

        public int TargetCount => attachments?.Length ?? 1;
        public Image GetTarget(int slot) => attachments != null ? attachments[slot] :
            slot == 0 ? Image : throw new ArgumentOutOfRangeException(nameof(slot));

        public bool ContainsTarget(Image candidate)
        {
            if (candidate == null) return false;
            Image source = candidate.GetRenderSource();
            if (source is DeviceImage device && ContainsNativeTarget(device.NativeImageData)) return true;
            for (int i = 0; i < TargetCount; i++)
            {
                if (ReferenceEquals(source, GetTarget(i)?.GetRenderSource())) return true;
            }
            return false;
        }

        internal bool ContainsNativeTarget(object resource)
        {
            if (resource == null) return false;
            for (int i = 0; i < TargetCount; i++)
                if (GetTarget(i)?.GetRenderSource() is DeviceImage attachment && ReferenceEquals(attachment.NativeImageData, resource)) return true;
            return false;
        }

        public Image Image { get; }
        public bool IsScreen => Image == null;
        internal bool IsLogicalScreen => IsScreen && !bypassScreenMapping;

        public bool Equals(HRenderContext other)
        {
            return ReferenceEquals(Image, other.Image) && ReferenceEquals(attachments, other.attachments) &&
                bypassScreenMapping == other.bypassScreenMapping;
        }

        public override bool Equals(object obj)
        {
            return obj is HRenderContext other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Image, attachments, bypassScreenMapping);
        }

        public static bool operator ==(HRenderContext left, HRenderContext right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(HRenderContext left, HRenderContext right)
        {
            return !left.Equals(right);
        }
    }

    public class RenderDevice
    {
        private HRenderContext currentContext = HRenderContext.Screen;
        private readonly Stack<RenderEffectDeviceState> renderEffectStateStack = new();
        private readonly ConditionalWeakTable<RenderEffectDefinition, RenderEffect> renderEffects = new();
        private RenderEffectPass activeRenderEffectPass;
        private RenderEffectParameterBlock activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
        protected Image CurrentImage => this.currentContext.Image;
        public RenderContext Context { get; internal set; }
        protected Image CurrentTarget => CurrentImage ?? Context.WhiteImage;
        public virtual bool SupportsRenderEffects => false;
        public virtual string RenderEffectBackend => string.Empty;
        public virtual uint RenderEffectApiVersion => 0;
        protected virtual int RenderEffectTextureSlotCount => RenderEffectPass.DefaultTextureSlotCount;

        public virtual bool Get3D()
        {
            return false;
        }

        public virtual bool CanFillPoly()
        {
            return true;
        }

        public virtual HRenderContext CreateContext(Image image, HRenderContext sharedContext)
        {
            return new HRenderContext(image);
        }

        public virtual void DeleteContext(HRenderContext context)
        {
        }

        public virtual void SetCurrentContext(HRenderContext context)
        {
            this.currentContext = Context?.ResolveFrameTarget(context) ?? context;
        }

        public virtual HRenderContext GetCurrentContext()
        {
            return this.currentContext;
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
                RenderEffectParameterSnapshot snapshot = default;
                this.activeRenderEffectParameters?.CreateSnapshot(out snapshot);
                OnRenderEffectStateChanged(this.activeRenderEffectPass, snapshot, this.activeRenderEffectContext);
            }
        }

        public RenderEffect GetEffect(RenderEffectDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ObjectDisposedException.ThrowIf(definition.IsDisposed, definition);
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
            if (!SupportsRenderEffects || !MatchesRenderEffectBackend(shader.Backend) || !MatchesRenderEffectApiVersion(shader))
            {
                return -1;
            }

            return shader.Stage == stage ? 200 : -1;
        }

        protected virtual RenderEffectPass CreateRenderEffectPass(WindFxPass definition, WindFxShader vertexShader, WindFxShader pixelShader)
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
            foreach (WindFxShader shader in definition.Shaders)
                if (shader.Stage == WindFxShaderStage.Compute)
                    return new UnsupportedRenderEffectPass(definition, null, null);

            WindFxShader vertexShader = SelectRenderEffectShader(definition.VertexShaders, WindFxShaderStage.Vertex);
            WindFxShader pixelShader = SelectRenderEffectShader(definition.FragmentShaders, WindFxShaderStage.Fragment);
            if ((definition.VertexShaders.Count > 0 && vertexShader == null) || (definition.FragmentShaders.Count > 0 && pixelShader == null))
            {
                return new UnsupportedRenderEffectPass(definition, vertexShader, pixelShader);
            }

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

        protected internal virtual void BeginRenderEffectPass(RenderEffectPass pass, RenderEffectParameterBlock parameters)
        {
            this.activeRenderEffectPass = pass;
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = this.currentContext;
            parameters.CreateSnapshot(out var snapshot);
            OnRenderEffectStateChanged(pass, snapshot, this.activeRenderEffectContext);
        }

        protected internal virtual void UpdateRenderEffectPassParameters(RenderEffectPass pass, RenderEffectParameterBlock parameters)
        {
            if (ReferenceEquals(this.activeRenderEffectPass, pass))
            {
                this.activeRenderEffectParameters = parameters;
                parameters.CreateSnapshot(out var snapshot);
                OnRenderEffectStateChanged(pass, snapshot, this.activeRenderEffectContext);
            }
        }

        protected internal virtual void EndRenderEffectPass(RenderEffectPass pass)
        {
            if (ReferenceEquals(this.activeRenderEffectPass, pass))
            {
                HRenderContext context = this.activeRenderEffectContext;
                this.activeRenderEffectPass = null;
                this.activeRenderEffectParameters = null;
                this.activeRenderEffectContext = default;
                OnRenderEffectStateChanged(null, default, context);
            }
        }

        protected virtual void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
        }

        private WindFxShader SelectRenderEffectShader(IReadOnlyList<WindFxShader> shaders, WindFxShaderStage stage)
        {
            WindFxShader selected = null;
            int selectedScore = -1;
            foreach (WindFxShader shader in shaders)
            {
                int score = ScoreRenderEffectShader(shader, stage);
                if (score > selectedScore)
                {
                    selected = shader;
                    selectedScore = score;
                }
            }

            return selected;
        }

        private bool MatchesRenderEffectBackend(string backend)
        {
            if (string.IsNullOrWhiteSpace(backend) || backend == "*")
            {
                return true;
            }

            string[] backends = backend.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (string candidate in backends)
            {
                if (candidate == "*" || string.Equals(candidate, RenderEffectBackend, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private bool MatchesRenderEffectApiVersion(WindFxShader shader)
        {
            return (shader.MinimumApiVersion == 0 || RenderEffectApiVersion >= shader.MinimumApiVersion) && (shader.MaximumApiVersion == 0 || RenderEffectApiVersion <= shader.MaximumApiVersion);
        }

        public virtual void Clear(Color color)
        {
            if (CurrentImage is MemoryImage memoryImage)
            {
                memoryImage.Clear(color);
            }
        }

        public virtual void ClearRect(Rect rect)
        {
            CurrentTarget?.ClearRect(rect);
        }

        public virtual void FillRect(Rect rect, Color color, int drawMode)
        {
            CurrentTarget?.FillRect(rect, color, drawMode);
        }

        public virtual void DrawRect(Rect rect, Color color, int drawMode)
        {
            CurrentTarget?.DrawRect(rect, color, drawMode);
        }

        public virtual void FillScanLines(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode)
        {
            CurrentTarget?.FillScanLines(spans, spanCount, color, drawMode);
        }

        public virtual void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode, ReadOnlySpan<byte> coverage, int coverX, int coverY, int coverWidth, int coverHeight)
        {
            CurrentTarget?.FillScanLinesWithCoverage(spans, spanCount, color, drawMode, coverage, coverX, coverY, coverWidth, coverHeight);
        }

        public virtual void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
            if (antiAlias)
            {
                CurrentTarget?.DrawLineAA(startX, startY, endX, endY, color, drawMode);
            }
            else
            {
                CurrentTarget?.DrawLine(startX, startY, endX, endY, color, drawMode);
            }
        }

        public virtual void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            CurrentTarget?.Blt(image, x, y, srcRect, color, drawMode);
        }

        public virtual void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            CurrentTarget?.BltMirror(image, x, y, srcRect, color, drawMode);
        }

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

            if (!Get3D())
            {
                if (mirror)
                {
                    CurrentTarget?.StretchBltMirror(image, PixelBounds(destRect), srcRect, PixelBounds(clipRect), color, drawMode, fastStretch);
                }
                else
                {
                    CurrentTarget?.StretchBlt(image, PixelBounds(destRect), srcRect, PixelBounds(clipRect), color, drawMode, fastStretch);
                }

                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            MakeQuad(image, destRect, srcRect, mirror, quad);
            BltTexturedQuad(image, quad, clipRect, color, drawMode, 0, 0, true);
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

            InlineArray2<InlineArray3<TriVertex>> triangles = new();
            triangles[0][0] = quad[0];
            triangles[0][1] = quad[1];
            triangles[0][2] = quad[2];
            triangles[1][0] = quad[1];
            triangles[1][1] = quad[3];
            triangles[1][2] = quad[2];
            BltTriangles(texture, triangles, 2, clipRect, color, drawMode, 0, 0, blend);
        }

        public void BltTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, FRect clipRect, Color color, int drawMode, float tx, float ty, bool blend)
        {
            ClipTriangles(texture, vertices, numTriangles, clipRect, color, drawMode, tx, ty, blend);
        }

        private void ClipTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, FRect clip, Color color, int drawMode, float tx, float ty, bool blend)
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
            Span<InlineArray3<TriVertex>> batch = stackalloc InlineArray3<TriVertex>[batchSize];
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
                    triangle.CopyTo(batch[count++]);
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

        private void SubmitBatch(Image texture, Span<InlineArray3<TriVertex>> vertices, Color color, int drawMode, bool blend)
        {
            SubmitTriangles(texture, vertices, vertices.Length, color, drawMode, 0, 0, blend);
        }

        protected virtual void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            CurrentTarget?.BltTrianglesTex(texture, vertices, numTriangles, new Rect(0, 0, CurrentTarget.Width, CurrentTarget.Height), color, drawMode, tx, ty, blend);
        }

        protected virtual void SubmitTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend)
        {
            InlineArray2<InlineArray3<TriVertex>> triangles = new();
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

            if (!Get3D())
            {
                FillRect(PixelBounds(rect), color, drawMode);
                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            quad[0] = new TriVertex((float)rect.X, (float)rect.Y);
            quad[1] = new TriVertex((float)(rect.X + rect.Width), (float)rect.Y);
            quad[2] = new TriVertex((float)rect.X, (float)(rect.Y + rect.Height));
            quad[3] = new TriVertex((float)(rect.X + rect.Width), (float)(rect.Y + rect.Height));
            SubmitTexturedQuad(null, quad, color, drawMode, 0, 0, true);
        }

        public bool FillPoly(ReadOnlySpan<Point> vertices, int numVertices, FRect? clipRect, Color color, int drawMode, float tx, float ty, bool convex)
        {
            if (!convex || !Get3D())
            {
                return false;
            }

            InlineArray3<TriVertex> triangle = new();
            Span<InlineArray3<TriVertex>> triangles = MemoryMarshal.CreateSpan(ref triangle, 1);
            for (int i = 1; i + 1 < Math.Min(numVertices, vertices.Length); i++)
            {
                triangle[0] = new TriVertex(vertices[0].X + tx, vertices[0].Y + ty);
                triangle[1] = new TriVertex(vertices[i].X + tx, vertices[i].Y + ty);
                triangle[2] = new TriVertex(vertices[i + 1].X + tx, vertices[i + 1].Y + ty);
                if (clipRect.HasValue)
                {
                    BltTriangles(null, triangles, 1, clipRect.Value, color, drawMode, 0, 0, true);
                }
                else
                {
                    SubmitTriangles(null, triangles, 1, color, drawMode, 0, 0, true);
                }
            }

            return true;
        }

        // ClearRect is a framebuffer sample operation, unlike drawing geometry.
        public void ClearRect(FRect rect)
        {
            ClearRect(PixelBounds(rect));
        }

        // Software pixel buffers must ultimately choose samples; never use this for GPU geometry.
        internal static Rect PixelBounds(FRect rect)
        {
            int left = (int)Math.Ceiling(rect.X - 0.5);
            int top = (int)Math.Ceiling(rect.Y - 0.5);
            return new Rect(left, top, Math.Max(0, (int)Math.Ceiling(rect.X + rect.Width - 0.5) - left), Math.Max(0, (int)Math.Ceiling(rect.Y + rect.Height - 0.5) - top));
        }

        private readonly record struct RenderEffectDeviceState(RenderEffectPass Pass, RenderEffectParameterBlock Parameters, HRenderContext Context);
    }

    internal sealed class FixedFunctionRenderEffectPass : RenderEffectPass
    {
        public FixedFunctionRenderEffectPass(WindFxPass definition) : base(definition, null, null)
        {
        }

        public override bool IsValid => true;

        protected override void OnBegin(RenderDevice device, HRenderContext context, RenderEffectParameterBlock parameters)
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

        protected override void OnBegin(RenderDevice device, HRenderContext context, RenderEffectParameterBlock parameters)
        {
            this.activeDevice = device;
            device.BeginRenderEffectPass(this, parameters);
        }

        protected override void OnUpdateParameters(RenderEffectParameterBlock parameters)
        {
            this.activeDevice?.UpdateRenderEffectPassParameters(this, parameters);
        }

        protected override void OnEnd(RenderDevice device, HRenderContext context)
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

        protected override void OnBegin(RenderDevice device, HRenderContext context, RenderEffectParameterBlock parameters)
        {
            throw new NotSupportedException($"Render effect pass '{Definition.Name}' has no shader variant for backend '{device.RenderEffectBackend}'.");
        }
    }

    public sealed class NullRenderDevice : RenderDevice
    {
        public override bool CanFillPoly()
        {
            return false;
        }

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

        protected override void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
        }
    }
}
