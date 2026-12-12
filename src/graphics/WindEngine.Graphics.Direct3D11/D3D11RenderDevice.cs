using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D11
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

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            this.driver.SetRenderEffectState(pass, parameters, context);
        }

        protected override void OnBindTargets(RenderTargetBinding targets) => driver.BindTargets(targets);

        public override void Clear(Color color)
        {
            this.driver.Clear(color);
        }

        public override void ClearRect(Rect rect)
        {
            this.driver.ClearRect(rect);
        }

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
            if (color.Alpha == 0 || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            ConfigureTriangles(this.driver.GetWhitePixelImage(), drawMode, null);
            this.driver.AddQuad(this.driver.GetWhitePixelImage(), new FRect(rect.X, rect.Y, rect.Width, rect.Height), new Rect(0, 0, 1, 1), color, true, true, D3D11BatchEffects.None, drawMode == (int)DrawMode.Additive);
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
            ConfigureLines(drawMode, null);
            this.driver.AddColorVertex((float)startX, (float)startY, color);
            this.driver.AddColorVertex((float)endX, (float)endY, color);
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            ValidateSample(image);
            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, D3D11BatchEffects.None);
        }

        protected override void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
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
            ValidateSample(image);
            DrawPrimitive(image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, color, drawMode, D3D11BatchEffects.MirrorHorizontally);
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
