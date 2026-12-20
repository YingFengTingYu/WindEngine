using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
#nullable enable

namespace WindEngine.Graphics.OpenGL.WebGL
{
    internal sealed class WebGLRenderDevice(WebGLGraphicsDriver graphicsDriver) : RenderDevice
    {
        public override bool SupportsRenderEffects => graphicsDriver.SupportsRenderEffects;
        internal override bool UsesNativeIntegerConstants => true;
        public override string RenderEffectBackend => "webgl";
        public override uint RenderEffectApiVersion => graphicsDriver.ApiVersion;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            return base.ScoreRenderEffectShader(shader, stage);
        }

        internal override bool PrepareRenderEffectProgram(RenderEffectPass pass)
            => graphicsDriver.PrepareEffectProgram(pass);

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            graphicsDriver.SetRenderEffectState(pass, parameters, context);
        }

        public override void Clear(Color color)
        {
            graphicsDriver.ClearCurrentTarget(CurrentTargets, color);
        }

        public override void ClearRect(Rect rect)
        {
            graphicsDriver.ClearRect(CurrentTargets, rect);
        }

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
            graphicsDriver.FillRect(CurrentTargets, rect, color, drawMode);
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
            graphicsDriver.DrawLine(CurrentTargets, startX, startY, endX, endY, color, drawMode);
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            ValidateSample(image);
            graphicsDriver.Blt(CurrentTargets, image, x, y, srcRect, null, color, drawMode);
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            graphicsDriver.BltTriangles(CurrentTargets, texture, vertices, numTriangles, null, color, drawMode, tx, ty);
        }

        protected override bool TrySubmitScissoredQuad(Image texture, Span<TriangleVertices> triangles, FRect clip, Color color, int drawMode, bool blend)
        {
            // Preserve the original UV interpolation across color slices of a single glyph.
            // A pixel-center scissor is exact only for unscaled, single-sample targets.
            var target = CurrentTargets;
            if (RequireContext().GetTargetTransform(target) != null || target.Image?.GetRenderSource() is not DeviceImage { ActualSampleCount: 1 })
                return false;
            graphicsDriver.BltTriangles(target, texture, triangles, 2, PixelBounds(clip), color, drawMode, 0, 0);
            return true;
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            ValidateSample(image);
            graphicsDriver.StretchBlt(CurrentTargets, image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, null, color, drawMode, true);
        }

    }
}
