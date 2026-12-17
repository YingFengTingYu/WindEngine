using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using static WindEngine.Graphics.Direct3D8.D3D8Native;

namespace WindEngine.Graphics.Direct3D8;

public sealed unsafe partial class D3D8GraphicsDriver
{
    private struct Vertex
    {
        internal float X, Y, Z, Rhw;
        internal uint Diffuse;
        internal float U, V;
    }

    private Vertex[] vertices;
    private SurfaceImage source;
    private int count, mode;
    private bool immediate, linear;
    private Transform2D? camera;

    public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CheckDevice();
        immediate = sortMode == RenderSortMode.Immediate;
        camera = transform;
        Context.SpriteBatchBegan = true;
    }

    private void EnsureScene()
    {
        if (scene) return;
        Begin(device);
        scene = true;
    }

    private void EndScene()
    {
        FlushDraws();
        if (!scene) return;
        scene = false;
        End(device);
    }

    public void EndFrame()
    {
        try { EndScene(); }
        finally { Context.SpriteBatchBegan = false; camera = null; immediate = false; }
    }

    public void FlushDraws()
    {
        if (count == 0) return;
        int submitted = count;
        count = 0;
        if (lost) return;
        EnsureScene();
        Texture(device, source.Handle);
        // Without CLAMP use point sampling to avoid filtering across wrapped edges.
        bool filter = linear && CanClamp;
        Stage(device, 16, filter && (caps.Filter & 0x02000000) != 0 ? 2 : 1);
        Stage(device, 17, filter && (caps.Filter & 0x200) != 0 ? 2 : 1);
        Stage(device, 18, source.Levels <= 1 ? 0 : (caps.Filter & 0x20000) != 0 ? 2 : 1);

        // Fall back to ordinary premultiplied blending when a special factor is unavailable.
        bool multiply = mode == (int)DrawMode.Multiply && (caps.SourceBlend & 0x100) != 0;
        bool screenBlend = mode == (int)DrawMode.Screen && (caps.DestinationBlend & 8) != 0;
        bool destinationAlpha = mode == (int)DrawMode.SourceAlphaDestinationAlpha && (caps.DestinationBlend & 0x40) != 0;
        bool separate = target != null && (caps.Misc & 0x80) != 0 &&
            (multiply || destinationAlpha && (caps.SourceBlend & 0x10) != 0);
        State(device, 27, mode < 0 ? 0 : 1);
        if (mode >= 0)
        {
            State(device, 19, multiply ? 9 : 2); // DESTCOLOR or ONE
            State(device, 20, destinationAlpha ? 7 : screenBlend ? 4 : 6);
        }
        if (!separate) { Draw(submitted); return; }

        // D3D8 has no separate alpha blend equation. Preserve alpha in the RGB pass.
        try
        {
            State(device, 168, 7);
            Draw(submitted);
            State(device, 168, 8);
            State(device, 19, destinationAlpha ? 5 : 2);
            Draw(submitted);
        }
        finally { State(device, 168, 15); }
    }

    private void Draw(int submitted)
    {
        fixed (Vertex* data = vertices)
        {
            if (buffer != 0)
            {
                if (DrawBuffer(device, buffer, data, submitted, sizeof(Vertex))) return;
                Stream(device, 0, 0);
                Release(ref buffer);
            }
            DrawUser(device, data, submitted, sizeof(Vertex));
        }
    }

    private static uint Tint(int r, int g, int b, int a, bool additive)
    {
        // Additive sprites carry premultiplied RGB but zero source alpha.
        uint alpha = additive ? 0 : (uint)a << 24;
        return alpha | (uint)(((r * a + 127) / 255 << 16) | ((g * a + 127) / 255 << 8) | (b * a + 127) / 255);
    }

    private sealed class BatchDevice(D3D8GraphicsDriver owner) : TriangleBatchRenderDevice
    {
        public override string RenderEffectBackend => "d3d8";
        public override uint RenderEffectApiVersion => owner.version;

        protected override void OnBindTargets(RenderTargetBinding targets)
        {
            var next = targets.IsScreen ? null : owner.RequireSurface(targets.Image);
            if (next == owner.target) return;
            owner.FlushDraws();
            if (owner.lost) owner.target = next;
            else owner.BindTarget(next);
        }

        public override void Clear(Color color)
        {
            if (owner.lost) return;
            owner.FlushDraws();
            D3D8Native.Clear(owner.device, Tint(color.Red, color.Green, color.Blue, color.Alpha, false));
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> triangles, int numTriangles,
            Color color, int drawMode, float tx, float ty, bool blend)
        {
            if (owner.lost) return;
            ValidateSample(texture);
            var source = owner.RequireSurface(texture ?? Context.WhiteImage);
            if (source != owner.source || owner.mode != drawMode || owner.linear != blend)
            {
                owner.FlushDraws();
                owner.source = source;
                owner.mode = drawMode;
                owner.linear = blend;
            }
            bool additive = drawMode == (int)DrawMode.Additive;
            uint tint = Tint(color.Red, color.Green, color.Blue, color.Alpha, additive);
            uint mask = D3DLegacyTexture.ColorMask(source.Format);
            var camera = Context.GetTargetCamera(CurrentTargets) ?? owner.camera;
            var mapping = Context.GetTargetTransform(CurrentTargets);
            float width = texture == null ? 1 : texture.Width * texture.InvScale;
            float height = texture == null ? 1 : texture.Height * texture.InvScale;
            int left = texture?.TextureX ?? 0, top = texture?.TextureY ?? 0;
            for (int i = 0; i < numTriangles; i++)
            {
                // Destination-alpha blending must finish both passes before the next triangle.
                if (owner.count == owner.vertices.Length || drawMode == (int)DrawMode.SourceAlphaDestinationAlpha)
                    owner.FlushDraws();
                var triangle = triangles[i].AsReadOnlySpan();
                for (int j = 0; j < 3; j++)
                {
                    var v = triangle[j];
                    float x = v.X + tx, y = v.Y + ty;
                    if (camera is { } m)
                        (x, y) = (x * m.M00 + y * m.M01 + m.M02, x * m.M10 + y * m.M11 + m.M12);
                    if (mapping.HasValue) mapping.Value.Apply(ref x, ref y);
                    uint c = v.Color;
                    owner.vertices[owner.count++] = new Vertex
                    {
                        X = x - 0.5f, Y = y - 0.5f, Rhw = 1,
                        Diffuse = mask & (c == 0 ? tint : Tint((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24), additive)),
                        U = (v.U * width + left) / source.StorageWidth,
                        V = (v.V * height + top) / source.StorageHeight
                    };
                }
            }
            if (owner.immediate) owner.FlushDraws();
        }
    }
}
