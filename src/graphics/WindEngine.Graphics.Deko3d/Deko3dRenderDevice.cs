using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Deko3d
{
    internal sealed class Deko3dRenderDevice : RenderDevice
    {
        private readonly Deko3dGraphicsDriver driver;
        public Deko3dRenderDevice(Deko3dGraphicsDriver driver)
        {
            this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
        }

        public override bool SupportsRenderEffects => this.driver.SupportsRenderEffects;
        internal override bool UsesNativeIntegerConstants => true;
        public override string RenderEffectBackend => "deko3d";
        public override uint RenderEffectApiVersion => 1;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            if (!string.Equals(shader.Format, "dksh", StringComparison.OrdinalIgnoreCase) || shader.CodeKind != WindFxShaderCodeKind.Binary)
            {
                return -1;
            }

            return base.ScoreRenderEffectShader(shader, stage);
        }

        internal override bool PrepareRenderEffectProgram(RenderEffectPass pass)
        {
            try { return driver.TryGetRenderEffectProgram(pass, out _); }
            catch (InvalidDataException error)
            {
                Debug.Log(DebugType.Warn, $"[deko3d] Cannot create pass '{pass.Definition.Name}': {error.Message}");
                return false;
            }
        }

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            this.driver.SetRenderEffectState(pass, parameters, context);
        }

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

            ConfigureQuads(this.driver.GetWhitePixelImage(), drawMode, null);
            this.driver.AddQuad(this.driver.GetWhitePixelImage(), new FRect(rect.X, rect.Y, rect.Width, rect.Height), new Rect(0, 0, 1, 1), color, true, true, Deko3dBatchEffects.None, drawMode == (int)DrawMode.Additive);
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
            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, Deko3dBatchEffects.None);
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            EnsureHardwareTarget();
            if (numTriangles <= 0)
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
            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, Deko3dBatchEffects.MirrorHorizontally);
        }

        private void EnsureHardwareTarget()
        {
            if (CurrentImage != null && CurrentImage.GetRenderSource() is not Deko3dGraphicsDriver.Deko3dDeviceImage)
            {
                throw new InvalidOperationException("Deko3d backend requires an Deko3d render target.");
            }
        }

        private bool ConfigureTriangles(Image texture, int drawMode, Rect? clipRect, float offsetX = 0f, float offsetY = 0f)
        {
            return this.driver.ConfigureBatch(Deko3dPrimitiveType.Triangles, texture, drawMode, clipRect, offsetX, offsetY);
        }

        private bool ConfigureQuads(Image texture, int drawMode, Rect? clipRect, float offsetX = 0f, float offsetY = 0f)
        {
            return this.driver.ConfigureBatch(Deko3dPrimitiveType.IndexedQuads, texture, drawMode, clipRect, offsetX, offsetY);
        }

        private void ConfigureLines(int drawMode, Rect? clipRect)
        {
            this.driver.ConfigureBatch(Deko3dPrimitiveType.Lines, null, drawMode, clipRect, 0f, 0f);
        }

        private void DrawPrimitive(Image image, Rect destination, Rect source, Color color, int drawMode, Deko3dBatchEffects effects)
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
