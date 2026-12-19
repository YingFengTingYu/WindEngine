using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Metal
{
    using WindEngine;
    using System.Runtime.InteropServices;

    internal sealed class MetalRenderDevice : RenderDevice
    {
        private readonly MetalGraphicsDriver driver;
        public MetalRenderDevice(MetalGraphicsDriver driver)
        {
            this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
        }

        public override bool SupportsRenderEffects => this.driver.SupportsRenderEffects;
        internal override bool UsesNativeIntegerConstants => true;
        public override string RenderEffectBackend => "metal";
        public override uint RenderEffectApiVersion => driver.ShaderApiVersion;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            int score = base.ScoreRenderEffectShader(shader, stage);
            if (score < 0 || shader.CodeKind != WindFxShaderCodeKind.Source ||
                !string.Equals(shader.Format, "msl", StringComparison.OrdinalIgnoreCase)) return -1;
            return score + (int)shader.MinimumApiVersion;
        }

        internal override bool CanBindRenderEffectPass(RenderEffectPass pass)
            => driver.CanBindEffect(pass);

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            this.driver.SetRenderEffectState(pass, parameters, context);
        }

        private bool HasHardwareTarget => CurrentImage == null || CurrentImage.GetRenderSource() is MetalGraphicsDriver.MetalDeviceImage;

        protected override void OnBindTargets(RenderTargetBinding targets) => driver.BindTargets(targets);

        public override void Clear(Color color)
        {
            EnsureHardwareTarget();
            this.driver.Clear(color);
        }

        public override void ClearRect(Rect rect)
        {
            EnsureHardwareTarget();
            this.driver.ClearRect(rect);
        }

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
            EnsureHardwareTarget();
            if (color.Alpha == 0 || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            MetalGraphicsDriver.MetalDeviceImage whitePixel = this.driver.GetWhitePixelImage();
            ConfigureQuads(whitePixel, drawMode, null);
            this.driver.AddQuad(whitePixel, new FRect(rect.X, rect.Y, rect.Width, rect.Height), new Rect(0, 0, 1, 1), color, true, true, MetalBatchEffects.None, drawMode == (int)DrawMode.Additive);
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
            EnsureHardwareTarget();
            ConfigureLines(drawMode, null);
            this.driver.AddColorVertex((float)startX, (float)startY, color);
            this.driver.AddColorVertex((float)endX, (float)endY, color);
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            ValidateSample(image);
            EnsureHardwareTarget();
            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, MetalBatchEffects.None);
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            EnsureHardwareTarget();
            if (numTriangles <= 0 || vertices.Length == 0)
            {
                return;
            }

            if (!ConfigureTriangles(texture, drawMode, null, tx, ty))
            {
                return;
            }

            var flatVertices = MemoryMarshal.Cast<TriangleVertices, TriVertex>(vertices[..numTriangles]);
            MapTextureCoordinates(texture, flatVertices);
            this.driver.AddTriVertices(flatVertices, numTriangles, color);
        }

        protected override void SubmitTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend)
        {
            EnsureHardwareTarget();
            if (vertices.Length < 4 || !ConfigureQuads(texture, drawMode, null, tx, ty))
            {
                return;
            }

            Span<TriVertex> quad = vertices[..4];
            MapTextureCoordinates(texture, quad);

            this.driver.AddQuadVertices(quad, color);
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            ValidateSample(image);
            EnsureHardwareTarget();
            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, MetalBatchEffects.MirrorHorizontally);
        }

        private void EnsureHardwareTarget()
        {
            if (!HasHardwareTarget)
            {
                throw new InvalidOperationException("The macOS Metal backend does not support CPU render targets.");
            }
        }

        private bool ConfigureTriangles(Image texture, int drawMode, Rect? clipRect, float offsetX = 0f, float offsetY = 0f)
        {
            return this.driver.ConfigureBatch(MetalPrimitiveKind.Triangles, texture, drawMode, clipRect, offsetX, offsetY, false);
        }

        private bool ConfigureQuads(Image texture, int drawMode, Rect? clipRect, float offsetX = 0f, float offsetY = 0f)
        {
            return this.driver.ConfigureBatch(MetalPrimitiveKind.IndexedQuads, texture, drawMode, clipRect, offsetX, offsetY, false);
        }

        private void ConfigureLines(int drawMode, Rect? clipRect)
        {
            this.driver.ConfigureBatch(MetalPrimitiveKind.Lines, this.driver.GetWhitePixelImage(), drawMode, clipRect, 0f, 0f, false);
        }

        private void DrawPrimitive(Image image, Rect destination, Rect source, Color color, int drawMode, MetalBatchEffects effects)
        {
            if (source.Width <= 0 || source.Height <= 0 || destination.Width <= 0 || destination.Height <= 0)
            {
                return;
            }

            ConfigureQuads(image, drawMode, null);
            this.driver.AddQuad(image, new FRect(destination.X, destination.Y, destination.Width, destination.Height), source, color, true, true, effects, drawMode == (int)DrawMode.Additive);
        }
    }
}
