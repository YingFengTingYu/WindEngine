using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine
{
    internal sealed class D3D9RenderDevice : RenderDevice
    {
        private readonly D3D9GraphicsDriver driver;
        public D3D9RenderDevice(D3D9GraphicsDriver driver)
        {
            this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
        }

        public override bool SupportsRenderEffects => this.driver.SupportsWindFxRenderEffects;
        public override string RenderEffectBackend => "d3d9";
        public override uint RenderEffectApiVersion => 900;

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            if (pass != null)
            {
                this.driver.EnsureRenderEffectShaders(pass.VertexShader, pass.PixelShader, pass.Definition.FragmentShaders);
            }

            this.driver.SetRenderEffectState(pass, parameters, context);
        }

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            if (!IsD3D9Shader(shader, stage) || !this.driver.SupportsRenderEffectShaderProfile(stage, shader.Profile))
            {
                return base.ScoreRenderEffectShader(shader, stage);
            }

            return shader.Profile.ToLowerInvariant() switch
            {
                "ps_3_0" => 430,
                "ps_2_a" => 420,
                "ps_2_b" => 410,
                "vs_2_0" => 400,
                _ => -1
            };
        }

        protected override RenderEffectPass CreateRenderEffectPass(WindFxPass definition, WindFxShader vertexShader, WindFxShader pixelShader)
        {
            if (IsD3D9Shader(vertexShader, WindFxShaderStage.Vertex) && IsD3D9Shader(pixelShader, WindFxShaderStage.Fragment))
            {
                bool isValid = this.driver.EnsureRenderEffectShaders(vertexShader, pixelShader, definition.FragmentShaders);
                return new D3D9RenderEffectPass(this, definition, vertexShader, pixelShader, isValid);
            }

            return base.CreateRenderEffectPass(definition, vertexShader, pixelShader);
        }

        internal void BeginDeviceRenderEffect(RenderEffectPass pass, RenderEffectParameterBlock parameters, WindFxShader vertexShader, WindFxShader preferredPixelShader, IReadOnlyList<WindFxShader> pixelVariants)
        {
            this.driver.EnsureRenderEffectShaders(vertexShader, preferredPixelShader, pixelVariants);
            BeginRenderEffectPass(pass, parameters);
        }

        internal void UpdateDeviceRenderEffect(RenderEffectPass pass, RenderEffectParameterBlock parameters)
        {
            UpdateRenderEffectPassParameters(pass, parameters);
        }

        internal void EndDeviceRenderEffect(RenderEffectPass pass)
        {
            EndRenderEffectPass(pass);
        }

        private static bool IsD3D9Shader(WindFxShader shader, WindFxShaderStage stage)
        {
            return shader != null && shader.Stage == stage && shader.CodeKind == WindFxShaderCodeKind.Binary && string.Equals(shader.Backend, "d3d9", StringComparison.OrdinalIgnoreCase) && string.Equals(shader.Format, "d3d9-bytecode", StringComparison.OrdinalIgnoreCase);
        }

        private bool HasHardwareTarget => CurrentImage == null || CurrentImage.GetRenderSource() is D3D9GraphicsDriver.D3D9DeviceImage;

        public override bool Get3D()
        {
            return HasHardwareTarget;
        }

        public override void SetCurrentContext(HRenderContext context)
        {
            base.SetCurrentContext(context);
            if (HasHardwareTarget)
            {
                this.driver.SetCurrentContext(context);
            }
        }

        public override void Clear(Color color)
        {
            if (!HasHardwareTarget)
            {
                base.Clear(color);
                return;
            }

            this.driver.Clear(color);
        }

        public override void ClearRect(Rect rect)
        {
            if (!HasHardwareTarget)
            {
                base.ClearRect(rect);
                return;
            }

            this.driver.ClearRect(rect);
        }

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
            if (!HasHardwareTarget)
            {
                base.FillRect(rect, color, drawMode);
                return;
            }

            if (color.Alpha == 0 || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            ConfigureTriangles(this.driver.GetWhitePixelImage(), drawMode, null);
            this.driver.AddQuad(this.driver.GetWhitePixelImage(), new FRect(rect.X, rect.Y, rect.Width, rect.Height), new Rect(0, 0, 1, 1), color, true, true, D3D9BatchEffects.None, drawMode == (int)DrawMode.Additive);
        }

        public override void FillScanLines(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode)
        {
            if (!HasHardwareTarget)
            {
                base.FillScanLines(spans, spanCount, color, drawMode);
                return;
            }

            int count = Math.Min(spanCount, spans.Length);
            for (int i = 0; i < count; i++)
            {
                ImageSpan span = spans[i];
                FillRect(new Rect(span.X, span.Y, span.Width, 1), color, drawMode);
            }
        }

        public override void DrawRect(Rect rect, Color color, int drawMode)
        {
            FillRect(new Rect(rect.X, rect.Y, rect.Width + 1, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + rect.Height, rect.Width + 1, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
            FillRect(new Rect(rect.X + rect.Width, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
            if (!HasHardwareTarget)
            {
                base.DrawLine(startX, startY, endX, endY, color, drawMode, antiAlias);
                return;
            }

            ConfigureLines(drawMode, null);
            this.driver.AddColorVertex((float)startX, (float)startY, color);
            this.driver.AddColorVertex((float)endX, (float)endY, color);
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            if (!HasHardwareTarget)
            {
                base.Blt(image, x, y, srcRect, color, drawMode);
                return;
            }

            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, D3D9BatchEffects.None);
        }

        protected override void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            if (!HasHardwareTarget)
            {
                base.SubmitTriangles(texture, vertices, numTriangles, color, drawMode, tx, ty, blend);
                return;
            }

            if (!ConfigureTriangles(texture, drawMode, null, tx, ty))
            {
                return;
            }

            if (texture != null)
            {
                Image.AdjustTriangleTextureCoordinates(texture, vertices, numTriangles);
            }

            Span<TriVertex> flatVertices = MemoryMarshal.CreateSpan(ref vertices[0][0], numTriangles * 3);
            this.driver.AddTriVertices(flatVertices, numTriangles, color);
        }

        protected override void SubmitTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend)
        {
            if (!HasHardwareTarget)
            {
                base.SubmitTexturedQuad(texture, vertices, color, drawMode, tx, ty, blend);
                return;
            }

            if (vertices.Length < 4 || !ConfigureTriangles(texture, drawMode, null, tx, ty))
            {
                return;
            }

            Span<TriVertex> quad = vertices.Slice(0, 4);
            if (texture != null)
            {
                Image.AdjustTextureCoordinates(texture, quad);
            }

            this.driver.AddQuadVertices(quad, color);
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            if (!HasHardwareTarget)
            {
                base.BltMirror(image, x, y, srcRect, color, drawMode);
                return;
            }

            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, D3D9BatchEffects.MirrorHorizontally);
        }

        internal static Rect GetDeviceClipRect(RenderContext Context, Rect clipRect, Image target, Transform2D? transform)
        {
            if (target == null || ReferenceEquals(target, Context.WhiteImage))
            {
                Rect rect = TransformRect(clipRect, transform);
                Context.ScreenScales.Scale(ref rect);
                return rect.Intersection(new Rect(0, 0, Context.ScreenWidth, Context.ScreenHeight));
            }

            return clipRect.Intersection(new Rect(0, 0, target.Width, target.Height));
        }

        private static Rect TransformRect(Rect rect, Transform2D? transform)
        {
            if (!transform.HasValue)
            {
                return rect;
            }

            Transform2D current = transform.Value;
            Vector2 topLeft = current * new Vector2(rect.X, rect.Y);
            Vector2 topRight = current * new Vector2(rect.X + rect.Width, rect.Y);
            Vector2 bottomRight = current * new Vector2(rect.X + rect.Width, rect.Y + rect.Height);
            Vector2 bottomLeft = current * new Vector2(rect.X, rect.Y + rect.Height);
            float minX = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomRight.X, bottomLeft.X));
            float minY = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomRight.Y, bottomLeft.Y));
            float maxX = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomRight.X, bottomLeft.X));
            float maxY = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomRight.Y, bottomLeft.Y));
            int x = (int)Math.Floor(minX);
            int y = (int)Math.Floor(minY);
            return new Rect(x, y, Math.Max(0, (int)Math.Ceiling(maxX) - x), Math.Max(0, (int)Math.Ceiling(maxY) - y));
        }

        private bool ConfigureTriangles(Image texture, int drawMode, Rect? clipRect, float offsetX = 0f, float offsetY = 0f)
        {
            return this.driver.ConfigureBatch(D3D9PrimitiveType.Triangles, texture, drawMode, clipRect, offsetX, offsetY);
        }

        private void ConfigureLines(int drawMode, Rect? clipRect)
        {
            this.driver.ConfigureBatch(D3D9PrimitiveType.Lines, null, drawMode, clipRect, 0f, 0f);
        }

        private void DrawPrimitive(Image image, Rect destination, Rect source, Color color, int drawMode, D3D9BatchEffects effects)
        {
            if (source.Width <= 0 || source.Height <= 0 || destination.Width <= 0 || destination.Height <= 0)
            {
                return;
            }

            ConfigureTriangles(image, drawMode, null);
            this.driver.AddQuad(image, new FRect(destination.X, destination.Y, destination.Width, destination.Height), source, color, true, true, effects, drawMode == (int)DrawMode.Additive);
        }
    }

    internal sealed class D3D9RenderEffectPass : RenderEffectPass
    {
        private readonly D3D9RenderDevice renderDevice;
        private readonly bool isValid;
        public D3D9RenderEffectPass(D3D9RenderDevice renderDevice, WindFxPass definition, WindFxShader vertexShader, WindFxShader pixelShader, bool isValid) : base(definition, vertexShader, pixelShader)
        {
            this.renderDevice = renderDevice;
            this.isValid = isValid;
        }

        public override bool IsValid => this.isValid;

        protected override void OnBegin(RenderDevice device, HRenderContext context, RenderEffectParameterBlock parameters)
        {
            this.renderDevice.BeginDeviceRenderEffect(this, parameters, VertexShader, PixelShader, Definition.FragmentShaders);
        }

        protected override void OnUpdateParameters(RenderEffectParameterBlock parameters)
        {
            this.renderDevice.UpdateDeviceRenderEffect(this, parameters);
        }

        protected override void OnEnd(RenderDevice device, HRenderContext context)
        {
            this.renderDevice.EndDeviceRenderEffect(this);
        }
    }
}
