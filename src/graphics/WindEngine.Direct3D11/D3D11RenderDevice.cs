using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine
{
    internal sealed class D3D11RenderDevice : RenderDevice
    {
        private readonly D3D11GraphicsDriver driver;
        public D3D11RenderDevice(D3D11GraphicsDriver driver)
        {
            this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
        }

        public override bool SupportsRenderEffects => this.driver.SupportsRenderEffects;
        public override string RenderEffectBackend => "d3d11";
        public override uint RenderEffectApiVersion => driver.EffectFeatureVersion;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            int score = base.ScoreRenderEffectShader(shader, stage);
            if (score < 0) return score;
            uint feature = shader.Profile switch
            {
                "sm_4_0" or "vs_4_0" or "ps_4_0" => 1000,
                "sm_4_1" or "vs_4_1" or "ps_4_1" => 1010,
                "sm_5_0" or "vs_5_0" or "ps_5_0" => 1100,
                _ => 0
            };
            return feature <= RenderEffectApiVersion ? score + (int)feature : -1;
        }

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            this.driver.SetRenderEffectState(pass, parameters, context);
        }

        private bool HasHardwareTarget => CurrentImage == null || CurrentImage.GetRenderSource() is D3D11GraphicsDriver.D3D11DeviceImage;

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
            this.driver.AddQuad(this.driver.GetWhitePixelImage(), new FRect(rect.X, rect.Y, rect.Width, rect.Height), new Rect(0, 0, 1, 1), color, true, true, D3D11BatchEffects.None, drawMode == (int)DrawMode.Additive);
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

            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, D3D11BatchEffects.None);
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

            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, D3D11BatchEffects.MirrorHorizontally);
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
            return this.driver.ConfigureBatch(D3D11PrimitiveType.Triangles, texture, drawMode, clipRect, offsetX, offsetY);
        }

        private void ConfigureLines(int drawMode, Rect? clipRect)
        {
            this.driver.ConfigureBatch(D3D11PrimitiveType.Lines, null, drawMode, clipRect, 0f, 0f);
        }

        private void DrawPrimitive(Image image, Rect destination, Rect source, Color color, int drawMode, D3D11BatchEffects effects)
        {
            if (source.Width <= 0 || source.Height <= 0 || destination.Width <= 0 || destination.Height <= 0)
            {
                return;
            }

            ConfigureTriangles(image, drawMode, null);
            this.driver.AddQuad(image, new FRect(destination.X, destination.Y, destination.Width, destination.Height), source, color, true, true, effects, drawMode == (int)DrawMode.Additive);
        }
    }
}
