using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Runtime.CompilerServices;

namespace WindEngine.Graphics.WebGPU
{
    internal sealed class WebGPURenderDevice(WebGPUGraphicsDriver graphicsDriver) : RenderDevice
    {
        public override bool SupportsRenderEffects => graphicsDriver.SupportsRenderEffects;
        public override string RenderEffectBackend => "webgpu";
        public override uint RenderEffectApiVersion => 100;
        protected override int RenderEffectTextureSlotCount => 32;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            return base.ScoreRenderEffectShader(shader, stage);
        }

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
            graphicsDriver.Blt(CurrentTargets, image, x, y, srcRect, new Rect(0, 0, BackingWidth, BackingHeight), color, drawMode);
        }

        protected override void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            graphicsDriver.BltTriangles(CurrentTargets, texture, vertices, numTriangles, null, color, drawMode, tx, ty);
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            ValidateSample(image);
            graphicsDriver.StretchBlt(CurrentTargets, image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, new Rect(0, 0, BackingWidth, BackingHeight), color, drawMode, true);
        }

        private int BackingWidth => Context.GetTargetScales(CurrentTargets) != null ? graphicsDriver.BackBufferWidth : CurrentTargets.Image?.GetWidth() ?? graphicsDriver.BackBufferWidth;
        private int BackingHeight => Context.GetTargetScales(CurrentTargets) != null ? graphicsDriver.BackBufferHeight : CurrentTargets.Image?.GetHeight() ?? graphicsDriver.BackBufferHeight;
    }
}
