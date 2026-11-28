using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using RasterVertex = WindEngine.SoftwareImage.RasterVertex;

namespace WindEngine
{
    internal sealed class SoftwareRenderDevice : RenderDevice
    {
        private readonly SoftwareGraphicsDriver driver;
        private SoftwareEffectState effectState;
        private HRenderContext effectContext;
        private SoftwareEffectState ActiveEffect => effectContext == GetCurrentContext() ? effectState : null;
        public override bool SupportsRenderEffects => true;

        private SoftwareFragmentShader effectUnderCompilation;

        protected override RenderEffect CreateRenderEffect(RenderEffectDefinition definition)
        {
            driver.Effects.TryGet(definition.WindFx.Name, out effectUnderCompilation);
            try { return base.CreateRenderEffect(definition); }
            finally { effectUnderCompilation = null; }
        }

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            if (shader.Stage != stage) return -1;
            if (effectUnderCompilation != null) return 100;
            return shader.Backend == "software" && shader.Format == "wind.cpu" && driver.Effects.TryGet(shader.GetSourceText(), out _) ? 200 : -1;
        }

        protected override RenderEffectPass CreateRenderEffectPass(WindFxPass definition, WindFxShader vertex, WindFxShader pixel)
        {
            var shader = effectUnderCompilation;
            if (shader == null && pixel != null) driver.Effects.TryGet(pixel.GetSourceText(), out shader);
            return shader == null ? base.CreateRenderEffectPass(definition, vertex, pixel) : new SoftwareRenderEffectPass(definition, vertex, pixel, shader);
        }
        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            effectContext = context;
            effectState = pass is SoftwareRenderEffectPass software ? new SoftwareEffectState(software.Shader, parameters) : null;
        }

        public SoftwareRenderDevice(SoftwareGraphicsDriver driver)
        {
            this.driver = driver;
        }

        // Get3D selects the shared fractional-coordinate/triangle API, not GPU acceleration.
        public override bool Get3D() => true;
        public override bool CanFillPoly() => false;
        public override string RenderEffectBackend => "software";

        public override void SetCurrentContext(HRenderContext context)
        {
            if (!context.IsScreen)
            {
                SoftwareGraphicsDriver.RequireImage(context.Image);
            }

            base.SetCurrentContext(context);
        }

        public override void Clear(Color color) => this.driver.Target.Clear(color);
        public override void ClearRect(Rect rect) => DrawSolidQuad(rect, Color.Transparent, 0, false);
        public override void FillRect(Rect rect, Color color, int drawMode) => DrawSolidQuad(rect, color, drawMode, true);
        private void DrawSolidQuad(Rect rect, Color color, int drawMode, bool blend)
        {
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            Vector4 tint = SoftwareImage.ToColor(color);
            RasterVertex a = MakeVertex(new TriVertex(rect.X, rect.Y), null, tint, 0, 0);
            RasterVertex b = MakeVertex(new TriVertex(rect.X + rect.Width, rect.Y), null, tint, 0, 0);
            RasterVertex c = MakeVertex(new TriVertex(rect.X, rect.Y + rect.Height), null, tint, 0, 0);
            RasterVertex d = MakeVertex(new TriVertex(rect.X + rect.Width, rect.Y + rect.Height), null, tint, 0, 0);
            this.driver.Target.DrawMappedQuad(null, a, b, c, d, drawMode, blend, ActiveEffect);
        }

        public override void DrawRect(Rect rect, Color color, int drawMode)
        {
            FillRect(new Rect(rect.X, rect.Y, rect.Width + 1, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + rect.Height, rect.Width + 1, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
            FillRect(new Rect(rect.X + rect.Width, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
        }

        public override void FillScanLines(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode)
        {
            for (int i = 0; i < Math.Min(spanCount, spans.Length); i++)
            {
                FillRect(new Rect(spans[i].X, spans[i].Y, spans[i].Width, 1), color, drawMode);
            }
        }

        public override void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode, ReadOnlySpan<byte> coverage, int coverX, int coverY, int coverWidth, int coverHeight)
        {
            for (int i = 0; i < Math.Min(spanCount, spans.Length); i++)
            {
                ImageSpan span = spans[i];
                int y = span.Y - coverY;
                if (y < 0 || y >= coverHeight)
                {
                    continue;
                }

                for (int x = Math.Max(span.X, coverX); x < Math.Min(span.X + span.Width, coverX + coverWidth); x++)
                {
                    int index = y * coverWidth + x - coverX;
                    if ((uint)index < (uint)coverage.Length)
                    {
                        Color covered = color;
                        covered.Alpha = (color.Alpha * coverage[index] + 127) / 255;
                        FillRect(new Rect(x, span.Y, 1, 1), covered, drawMode);
                    }
                }
            }
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode, bool antiAlias)
        {
            this.driver.Target.DrawMappedLine(Project((float)startX, (float)startY), Project((float)endX, (float)endY), color, drawMode, antiAlias);
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            BltStretched(image, new FRect(x, y, srcRect.Width, srcRect.Height), srcRect, new FRect(x, y, srcRect.Width, srcRect.Height), color, drawMode, false, false);
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            BltStretched(image, new FRect(x, y, srcRect.Width, srcRect.Height), srcRect, new FRect(x, y, srcRect.Width, srcRect.Height), color, drawMode, false, true);
        }

        protected override void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend)
        {
            DrawTriangles(texture, vertices, numTriangles, color, drawMode, tx, ty, true);
        }

        protected override void SubmitTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend)
        {
            Vector4 tint = SoftwareImage.ToColor(color);
            this.driver.Target.DrawMappedQuad(texture, MakeVertex(vertices[0], texture, tint, tx, ty), MakeVertex(vertices[1], texture, tint, tx, ty), MakeVertex(vertices[2], texture, tint, tx, ty), MakeVertex(vertices[3], texture, tint, tx, ty), drawMode, true, ActiveEffect);
        }

        private void DrawTriangles(Image texture, Span<InlineArray3<TriVertex>> vertices, int count, Color color, int drawMode, float tx, float ty, bool blend)
        {
            count = Math.Min(count, vertices.Length);
            if (count <= 0)
            {
                return;
            }

            // RenderDevice's clipper submits batches of at most 128 triangles.
            Span<RasterVertex> mapped = stackalloc RasterVertex[384];
            Vector4 tint = SoftwareImage.ToColor(color);
            for (int offset = 0; offset < count; offset += 128)
            {
                int batch = Math.Min(128, count - offset);
                for (int i = 0; i < batch; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        mapped[i * 3 + j] = MakeVertex(vertices[offset + i][j], texture, tint, tx, ty);
                    }
                }

                this.driver.Target.DrawMappedTriangles(texture, mapped[..(batch * 3)], drawMode, true, ActiveEffect);
            }
        }

        private RasterVertex MakeVertex(TriVertex vertex, Image texture, Vector4 tint, float tx, float ty)
        {
            System.Numerics.Vector2 position = Project(vertex.X + tx, vertex.Y + ty);
            System.Numerics.Vector2 uv = new(vertex.U, vertex.V);
            if (texture != null)
            {
                uv.X = vertex.U * texture.GetWidth() * texture.InvScale + texture.S;
                uv.Y = vertex.V * texture.GetHeight() * texture.InvScale + texture.T;
            }

            Vector4 color = vertex.Color == 0 ? tint : SoftwareImage.ToColor(new Color((int)((vertex.Color >> 16) & 255), (int)((vertex.Color >> 8) & 255), (int)(vertex.Color & 255), (int)(vertex.Color >> 24)));
            return new RasterVertex(position, uv, color);
        }

        private System.Numerics.Vector2 Project(float x, float y)
        {
            if (GetCurrentContext().IsScreen)
            {
                if (this.driver.TransformVersion != Context.TransformStackVersion)
                {
                    this.driver.FrameTransform = Context.TransformStack.Count == 0 ? null : Context.TransformStack.Peek();
                    this.driver.TransformVersion = Context.TransformStackVersion;
                }

                if (this.driver.FrameTransform.HasValue)
                {
                    WindEngine.Vector2 point = this.driver.FrameTransform.Value.Transform(new WindEngine.Vector2(x, y));
                    x = point.X;
                    y = point.Y;
                }

                ScreenScales scales = Context.ScreenScales;
                if (scales != null)
                {
                    x = x * scales.ScaleRatioX + scales.TranslationX;
                    y = y * scales.ScaleRatioY + scales.TranslationY;
                }
            }
            else
            {
                Image target = GetCurrentContext().Image;
                float scale = target.InvScale > 0 ? target.InvScale : 1;
                x = x * scale + target.S;
                y = y * scale + target.T;
            }

            return new System.Numerics.Vector2(x, y);
        }
    }
}
