using System.Runtime.CompilerServices;

namespace WindEngine
{
    internal sealed class WebGPURenderDevice(WebGPUGraphicsDriver graphicsDriver) : RenderDevice
    {
        public override bool Get3D() => true;
        public override bool SupportsRenderEffects => graphicsDriver.SupportsRenderEffects;
        public override string RenderEffectBackend => "webgpu";
        public override uint RenderEffectApiVersion => 100;
        protected override int RenderEffectTextureSlotCount => 32;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            return base.ScoreRenderEffectShader(shader, stage);
        }

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            graphicsDriver.SetRenderEffectState(pass, parameters, context);
        }

        public override void Clear(Color color)
        {
            graphicsDriver.ClearCurrentTarget(GetCurrentContext(), color);
        }

        public override void ClearRect(Rect rect)
        {
            graphicsDriver.ClearRect(GetCurrentContext(), rect);
        }

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
            graphicsDriver.FillRect(GetCurrentContext(), rect, color, drawMode);
        }

        public override void DrawRect(Rect rect, Color color, int drawMode)
        {
            graphicsDriver.FillRect(GetCurrentContext(), new Rect(rect.X, rect.Y, rect.Width + 1, 1), color, drawMode);
            graphicsDriver.FillRect(GetCurrentContext(), new Rect(rect.X, rect.Y + rect.Height, rect.Width + 1, 1), color, drawMode);
            graphicsDriver.FillRect(GetCurrentContext(), new Rect(rect.X, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
            graphicsDriver.FillRect(GetCurrentContext(), new Rect(rect.X + rect.Width, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
        }

        public override bool CanFillPoly()
        {
            return true;
        }

        public override void FillScanLines(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode)
        {
            int count = Math.Min(spanCount, spans.Length);
            for (int i = 0; i < count; i++)
            {
                ImageSpan span = spans[i];
                graphicsDriver.FillRect(GetCurrentContext(), new Rect(span.X, span.Y, span.Width, 1), color, drawMode);
            }
        }

        public override void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode, ReadOnlySpan<byte> coverage, int coverX, int coverY, int coverWidth, int coverHeight)
        {
            FillScanLines(spans, spanCount, color, drawMode);
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
            graphicsDriver.DrawLine(GetCurrentContext(), startX, startY, endX, endY, color, drawMode);
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            graphicsDriver.Blt(GetCurrentContext(), image, x, y, srcRect, new Rect(0, 0, BackingWidth, BackingHeight), color, drawMode);
        }

        protected override void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            graphicsDriver.BltTriangles(GetCurrentContext(), texture, vertices, numTriangles, null, color, drawMode, tx, ty);
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            graphicsDriver.StretchBlt(GetCurrentContext(), image, new Rect(x, y, srcRect.Width, srcRect.Height), srcRect, new Rect(0, 0, BackingWidth, BackingHeight), color, drawMode, true);
        }

        private int BackingWidth => Context.GetTargetScales(GetCurrentContext()) != null ? graphicsDriver.BackBufferWidth : GetCurrentContext().Image?.GetWidth() ?? graphicsDriver.BackBufferWidth;
        private int BackingHeight => Context.GetTargetScales(GetCurrentContext()) != null ? graphicsDriver.BackBufferHeight : GetCurrentContext().Image?.GetHeight() ?? graphicsDriver.BackBufferHeight;
    }
}
