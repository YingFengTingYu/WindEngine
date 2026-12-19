using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Gnm;

public sealed partial class GnmGraphicsDriver
{
    private sealed class Device(GnmGraphicsDriver owner) : TriangleBatchRenderDevice
    {
        public override string RenderEffectBackend => "gnm";
        public override uint RenderEffectApiVersion => 1;
        public override bool SupportsRenderEffects => true;
        protected override int RenderEffectTextureSlotCount => 2;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage) =>
            shader.CodeKind == WindFxShaderCodeKind.Binary && shader.Format == "gfx700-sprite"
                ? base.ScoreRenderEffectShader(shader, stage) : -1;

        internal override bool PrepareRenderEffectProgram(RenderEffectPass pass) => owner.PrepareProgram(pass.Program);

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass,
            RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            owner.FlushDraws();
            owner.selected = null;
            owner.namedSource = owner.namedDetail = null;
            if (pass?.Program == null) return;
            var program = owner.programs[pass.Program];
            if (program.Dual && context.TargetCount != 2)
                throw new NotSupportedException("This GNM effect requires two color attachments.");
            owner.namedSource = pass.TextureSlots.Length != 0 ? pass.TextureSlots[0] : null;
            if (program.Table)
                owner.namedDetail = pass.TextureSlots[1] ?? Context.WhiteImage;
            program.SetConstants(parameters);
            owner.selected = program;
        }

        protected override void OnBindTargets(RenderTargetBinding targets)
        {
            if (targets.TargetCount > 2) throw new NotSupportedException("GNM supports two color attachments.");
            var next = targets.IsScreen ? null : (Surface)owner.RequireDevice(targets.Image);
            var second = targets.TargetCount > 1 ? (Surface)owner.RequireDevice(targets.GetTarget(1)) : null;
            if (next?.Immutable == true) throw new NotSupportedException("GNM cannot render to a BC or mipmapped texture.");
            if (next == owner.target && second == owner.secondTarget) return;
            owner.FlushDraws();
            owner.target = next;
            owner.secondTarget = second;
        }

        private void Select(Image image, int mode, bool linear, GnmScissor? clip = null)
        {
            for (int i = 0; i < CurrentTargets.TargetCount; ++i)
                if (CurrentTargets.GetTarget(i) is { IsDisposed: true }) throw new ObjectDisposedException("Render target");
            if (mode < Replace || mode > (int)DrawMode.SourceAlphaDestinationAlpha)
                throw new NotSupportedException($"Unsupported GNM draw mode {mode}.");
            ValidateSample(image);
            var source = (Surface)owner.RequireDevice(image ?? Context.WhiteImage);
            Surface detail = null;
            if (mode != Replace && owner.selected?.Dual == true && owner.secondTarget == null)
                throw new InvalidOperationException("Bind both targets before drawing the GNM effect.");
            if (mode != Replace && owner.selected?.Table == true)
            {
                ValidateSample(owner.namedDetail);
                detail = (Surface)owner.RequireDevice(owner.namedDetail);
            }
            if (owner.source == source && owner.detail == detail && owner.mode == mode &&
                owner.linear == linear && owner.scissor == clip) return;
            owner.FlushDraws();
            owner.source = source;
            owner.detail = detail;
            owner.mode = mode;
            owner.linear = linear;
            owner.scissor = clip;
        }

        public override void Clear(Color color)
        {
            // Always cover the physical attachment regardless of the logical viewport or camera.
            Select(null, Replace, false);
            owner.FlushDraws();
            var v = new GnmVertex { X = -1, Y = 1, R = color.Red / 255f, G = color.Green / 255f,
                B = color.Blue / 255f, A = color.Alpha / 255f };
            owner.batch[0] = v;
            v.X = 1;
            owner.batch[1] = owner.batch[3] = v;
            v.X = -1;
            v.Y = -1;
            owner.batch[2] = owner.batch[5] = v;
            v.X = 1;
            owner.batch[4] = v;
            owner.count = 6;
            if (owner.immediate) owner.FlushDraws();
        }

        protected override bool TrySubmitScissoredQuad(Image texture, Span<TriangleVertices> triangles,
            FRect clip, Color color, int drawMode, bool blend)
        {
            // WindEngine clips before applying the camera. Only substitute a GPU
            // scissor when those logical coordinates already denote screen pixels.
            var map = Context.GetTargetTransform(CurrentTargets);
            if (owner.target?.ActualSampleCount > 1 || (map.HasValue && map.Value != RenderTargetTransform.Identity) ||
                (Context.GetTargetCamera(CurrentTargets) ?? owner.camera).HasValue)
                return false;
            var area = PixelBounds(clip).Intersection(new Rect(0, 0, owner.ViewportWidth, owner.ViewportHeight));
            if (!area.IsEmpty())
                Submit(texture, triangles, 2, color, drawMode, 0, 0, blend,
                    new GnmScissor(area.X, area.Y, area.X + area.Width, area.Y + area.Height));
            return true;
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles,
            Color color, int drawMode, float tx, float ty, bool blend) =>
            Submit(texture, vertices, numTriangles, color, drawMode, tx, ty, blend, null);

        private void Submit(Image texture, Span<TriangleVertices> vertices, int numTriangles,
            Color color, int drawMode, float tx, float ty, bool blend, GnmScissor? clip)
        {
            if (drawMode != Replace && owner.namedSource != null) texture = owner.namedSource;
            Select(texture, drawMode, blend, clip);
            float sx = 2f / owner.ViewportWidth, sy = 2f / owner.ViewportHeight;
            var camera = Context.GetTargetCamera(CurrentTargets) ?? owner.camera;
            var mapping = Context.GetTargetTransform(CurrentTargets);
            float du = 1, dv = 1, u0 = 0, v0 = 0;
            if (texture != null)
            {
                du = texture.Width * texture.InvScale / texture.TextureWidth;
                dv = texture.Height * texture.InvScale / texture.TextureHeight;
                u0 = (float)texture.TextureX / texture.TextureWidth;
                v0 = (float)texture.TextureY / texture.TextureHeight;
            }

            for (int i = 0; i < numTriangles; i++)
            {
                if (owner.count == owner.batch.Length) owner.FlushDraws();
                foreach (ref readonly var v in vertices[i].AsReadOnlySpan())
                {
                    float x = v.X + tx, y = v.Y + ty;
                    if (camera is { } m)
                        (x, y) = (x * m.M00 + y * m.M01 + m.M02, x * m.M10 + y * m.M11 + m.M12);
                    if (mapping is { } map) map.Apply(ref x, ref y);
                    // Texture data is already premultiplied. Apply alpha to the tint once.
                    uint argb = v.Color;
                    float a = (argb == 0 ? color.Alpha : (byte)(argb >> 24)) / 255f;
                    float tint = a / 255f;
                    owner.batch[owner.count++] = new GnmVertex
                    {
                        X = x * sx - 1, Y = 1 - y * sy,
                        U = u0 + v.U * du, V = v0 + v.V * dv,
                        R = (argb == 0 ? color.Red : (byte)(argb >> 16)) * tint,
                        G = (argb == 0 ? color.Green : (byte)(argb >> 8)) * tint,
                        B = (argb == 0 ? color.Blue : (byte)argb) * tint,
                        A = a
                    };
                }
            }
            if (owner.immediate) owner.FlushDraws();
        }
    }
}
