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
        protected override int RenderEffectTextureSlotCount => 1;

        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage) =>
            shader.CodeKind == WindFxShaderCodeKind.Binary && shader.Format == "gfx700-sprite"
                ? base.ScoreRenderEffectShader(shader, stage) : -1;

        internal override bool PrepareRenderEffectProgram(RenderEffectPass pass) => owner.PrepareProgram(pass.Program);

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass,
            RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            owner.FlushDraws();
            owner.selected = null;
            owner.namedSource = null;
            if (pass?.Program == null) return;
            var program = owner.programs[pass.Program];
            if (program.Sampler != null && pass.NamedTextures != null &&
                pass.NamedTextures.TryGetValue(program.Sampler, out var image))
            {
                ValidateSample(image);
                owner.namedSource = image;
            }
            program.SetConstants(parameters);
            owner.selected = program;
        }

        protected override void OnBindTargets(RenderTargetBinding targets)
        {
            if (targets.TargetCount != 1) throw new NotSupportedException("GNM supports one color attachment.");
            var next = targets.IsScreen ? null : (Surface)owner.RequireDevice(targets.Image);
            if (next?.Compressed == true) throw new NotSupportedException("GNM cannot render to a BC texture.");
            if (next == owner.target) return;
            owner.FlushDraws();
            owner.target = next;
        }

        private void Select(Image image, int mode, bool linear)
        {
            if (CurrentImage is { IsDisposed: true }) throw new ObjectDisposedException("Render target");
            if (mode < Replace || mode > (int)DrawMode.SourceAlphaDestinationAlpha)
                throw new NotSupportedException($"Unsupported GNM draw mode {mode}.");
            ValidateSample(image);
            var source = (Surface)owner.RequireDevice(image ?? Context.WhiteImage);
            if (owner.source == source && owner.mode == mode && owner.linear == linear) return;
            owner.FlushDraws();
            owner.source = source;
            owner.mode = mode;
            owner.linear = linear;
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

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles,
            Color color, int drawMode, float tx, float ty, bool blend)
        {
            if (drawMode != Replace && owner.namedSource != null) texture = owner.namedSource;
            Select(texture, drawMode, blend);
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
