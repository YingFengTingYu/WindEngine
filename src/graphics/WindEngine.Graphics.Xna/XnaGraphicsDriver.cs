using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using Targets = WindEngine.Graphics.Rendering.RenderTargetBinding;

namespace WindEngine.Graphics.Xna
{
    using Xna = Microsoft.Xna.Framework;

    /// <summary>Optional host support for changing the XNA device manager's orientations.</summary>
    public interface IXnaOrientationHost
    {
        RenderDisplayOrientation SupportedOrientations { get; set; }
    }

    /// <summary>WindEngine 2D triangle batches submitted directly to the XNA 4 Reach device.</summary>
    public sealed partial class XnaGraphicsDriver : PhoneMeshDriver, IGraphicsDriver, IGraphicsBudgetSource, IGraphicsProfileSource, IMultisampleRenderTargetDriver
    {
        WindEngine.Graphics.Rendering.GraphicsProfile IGraphicsProfileSource.Profile => new(FeatureSupport.Limited, Submission: GeometrySubmission.UserPrimitives);

        private sealed class Surface : DeviceImage
        {
            internal Texture2D Texture;
            internal Surface(XnaGraphicsDriver owner, Texture2D texture)
                : base(owner, texture.Width, texture.Height, texture is RenderTarget2D)
            {
                Texture = texture;
                owner.images.Add(this);
            }

            protected override void ReleaseResource()
            {
                var owner = (XnaGraphicsDriver)GraphicsDriver;
                if (!owner.disposed) owner.FlushDraws();
                owner.images.Remove(this);
                Texture.Dispose();
            }
        }

        private sealed class Device : TriangleBatchRenderDevice
        {
            private readonly XnaGraphicsDriver owner;
            public override string RenderEffectBackend => "xna";
            public Device(XnaGraphicsDriver owner) { this.owner = owner; }

            protected override void OnBindTargets(Targets targets)
            {
                if (targets.TargetCount != 1) throw new NotSupportedException("XNA Reach supports one color target.");
                var next = targets.IsScreen ? null : (RenderTarget2D)owner.TextureOf(targets.Image);
                if (owner.target == next) return;
                owner.FlushDraws();
                owner.graphics.Textures[0] = null;
                owner.graphics.SetRenderTarget(next);
                owner.target = next;
            }

            internal void CheckSample(Image image) => ValidateSample(image);

            public override void Clear(Color color)
            {
                owner.FlushDraws();
                owner.graphics.Clear(ToColor(color));
            }

            protected override bool TrySubmitScissoredQuad(Image texture, Span<TriangleVertices> triangles,
                FRect clip, Color color, int drawMode, bool blend)
            {
                // Round only in native pixels. Fractional transforms, cameras and MSAA use Core clipping.
                var map = Context.GetTargetTransform(CurrentTargets);
                if ((map.HasValue && map.Value != RenderTargetTransform.Identity) ||
                    (Context.GetTargetCamera(CurrentTargets) ?? owner.camera).HasValue ||
                    (owner.target?.MultiSampleCount ?? owner.graphics.PresentationParameters.MultiSampleCount) > 1)
                    return false;
                var bounds = PixelBounds(clip).Intersection(new Rect(0, 0, owner.ViewportWidth, owner.ViewportHeight));
                if (!bounds.IsEmpty()) Submit(texture, triangles, 2, color, drawMode, 0, 0, blend, Area(bounds));
                return true;
            }

            protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles,
                Color color, int drawMode, float tx, float ty, bool blend) =>
                Submit(texture, vertices, numTriangles, color, drawMode, tx, ty, blend, null);

            private void Submit(Image texture, Span<TriangleVertices> vertices, int numTriangles,
                Color color, int drawMode, float tx, float ty, bool blend, Xna.Rectangle? clip)
            {
                ValidateSample(texture);
                Texture2D source = owner.TextureOf(texture ?? Context.WhiteImage);
                BlendState state;
                if (drawMode == Replace) state = BlendState.Opaque;
                else if (drawMode == (int)DrawMode.Normal || drawMode == (int)DrawMode.Additive)
                    state = BlendState.AlphaBlend;
                else if (drawMode == (int)DrawMode.SourceAlphaDestinationAlpha) state = owner.destinationAlpha;
                else if (drawMode == (int)DrawMode.Multiply) state = owner.multiply;
                else if (drawMode == (int)DrawMode.Screen) state = owner.screen;
                else throw new NotSupportedException("Unsupported XNA draw mode " + drawMode);

                var sampler = blend ? SamplerState.LinearClamp : SamplerState.PointClamp;
                if (owner.texture != source || owner.blending != state || owner.sampling != sampler || owner.clip != clip)
                {
                    owner.FlushDraws();
                    owner.texture = source;
                    owner.blending = state;
                    owner.sampling = sampler;
                    owner.clip = clip;
                }
                bool additive = drawMode == (int)DrawMode.Additive;
                var tint = Tint(color.Red, color.Green, color.Blue, color.Alpha, additive);
                var transform = Context.GetTargetCamera(CurrentTargets) ?? owner.camera;
                var mapping = Context.GetTargetTransform(CurrentTargets);
                for (int i = 0; i < numTriangles; i++)
                {
                    // This RGB equation reads destination alpha. Finish both passes of every
                    // triangle before a potentially overlapping triangle can read the target.
                    if (owner.count == owner.batch.Length || state == owner.destinationAlpha) owner.FlushDraws();
                    ref var triangle = ref vertices[i];
                    for (int j = 0; j < 3; j++)
                    {
                        var v = triangle.AsReadOnlySpan(j);
                        float x = v.X + tx, y = v.Y + ty;
                        if (transform.HasValue)
                        {
                            var m = transform.Value;
                            float before = x;
                            x = before * m.M00 + y * m.M01 + m.M02;
                            y = before * m.M10 + y * m.M11 + m.M12;
                        }
                        if (mapping.HasValue) mapping.Value.Apply(ref x, ref y);
                        if (texture != null)
                        {
                            v.U = (v.U * texture.Width * texture.InvScale + texture.TextureX) / texture.TextureWidth;
                            v.V = (v.V * texture.Height * texture.InvScale + texture.TextureY) / texture.TextureHeight;
                        }
                        uint c = v.Color;
                        var vertexColor = c == 0 ? tint :
                            Tint((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24), additive);
                        owner.batch[owner.count++] = new VertexPositionColorTexture(
                            new Xna.Vector3(x, y, 0), vertexColor, new Xna.Vector2(v.U, v.V));
                    }
                }
                if (owner.immediate) owner.FlushDraws();
            }
        }

        private readonly GraphicsDevice graphics;
        private readonly IGraphicsDriverHost host;
        private readonly BasicEffect effect;
        // Reach requires identical RGB and alpha factors. Use channel masks when the
        // engine's equations differ, keeping destination alpha intact during the RGB pass.
        private static BlendState Channels(Blend source, Blend destination, ColorWriteChannels channels) =>
            new BlendState
            {
                ColorSourceBlend = source, AlphaSourceBlend = source,
                ColorDestinationBlend = destination, AlphaDestinationBlend = destination,
                ColorWriteChannels = channels
            };

        private const ColorWriteChannels Rgb = ColorWriteChannels.Red | ColorWriteChannels.Green | ColorWriteChannels.Blue;
        private readonly BlendState destinationAlpha = Channels(Blend.One, Blend.DestinationAlpha, Rgb);
        private readonly BlendState squaredAlpha = Channels(Blend.SourceAlpha, Blend.DestinationAlpha, ColorWriteChannels.Alpha);
        private readonly BlendState multiply = Channels(Blend.DestinationColor, Blend.InverseSourceAlpha, Rgb);
        private readonly BlendState overAlpha = Channels(Blend.One, Blend.InverseSourceAlpha, ColorWriteChannels.Alpha);
        private readonly BlendState screen = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.InverseSourceColor,
            AlphaSourceBlend = Blend.One,
            // The alpha component of InverseSourceColor already equals 1 - source alpha.
            AlphaDestinationBlend = Blend.InverseSourceColor
        };
        private readonly RasterizerState scissor = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };
        private Xna.Rectangle? clip;
        private bool scissorFrame;
        private readonly HashSet<Surface> images = new();
        private readonly VertexPositionColorTexture[] batch = new VertexPositionColorTexture[1536];
        private Texture2D texture;
        private RenderTarget2D target;
        private BlendState blending;
        private SamplerState sampling;
        private Transform2D? camera;
        private int count;
        private bool disposed, immediate;

        public XnaGraphicsDriver(GraphicsDevice graphics, IGraphicsDriverHost host)
        {
            this.graphics = graphics ?? throw new ArgumentNullException(nameof(graphics));
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            effect = new BasicEffect(graphics) { TextureEnabled = true, VertexColorEnabled = true };
            RenderDevice = new Device(this);
            SetPreferredBackBufferSize(host.BackBufferWidth, host.BackBufferHeight);
        }

        public RenderDevice RenderDevice { get; }
        public RenderContext? Context => RenderDevice.Context;
        public ComputeDevice? ComputeDevice => null;
        protected internal override bool IsDisposed => disposed;

        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
        {
            long limit = Microsoft.Phone.Info.DeviceStatus.ApplicationMemoryUsageLimit;
            long used = Microsoft.Phone.Info.DeviceStatus.ApplicationCurrentMemoryUsage;
            if (limit <= 0 || used < 0) return default;
            // Reach shares the phone's application memory quota with managed resources.
            long free = Math.Max(0L, limit - used);
            return new GraphicsBudgetEstimate(Math.Min(limit / 3, (trackedBytes + free) / 2),
                GraphicsBudgetSource.SharedMemory);
        }
        public int MaxColorTargets => 1;
        public int BackBufferWidth => host.BackBufferWidth;
        public int BackBufferHeight => host.BackBufferHeight;
        public int PreferredBackBufferWidth { get; private set; }
        public int PreferredBackBufferHeight { get; private set; }
        public int ViewportWidth => graphics.Viewport.Width;
        public int ViewportHeight => graphics.Viewport.Height;
        public int DisplayWidth => host.DisplayWidth;
        public int DisplayHeight => host.DisplayHeight;
        public bool CanToggleFullScreen => false;
        public bool IsFullScreen => host.IsFullScreen;
        public bool SupportsRenderEffects => false;

        public void SetPreferredBackBufferSize(int width, int height)
        {
            ValidateReachSize(width, height);
            PreferredBackBufferWidth = width;
            PreferredBackBufferHeight = height;
        }
        public void ApplyScreenChanges() => host.SetPreferredWindowSize(PreferredBackBufferWidth, PreferredBackBufferHeight);
        public void ToggleFullScreen() => host.ToggleFullScreen();
        public void SetFullScreen(bool fullScreen) => host.SetFullScreen(fullScreen);
        public void SetHardwareModeSwitch(bool enabled)
        {
            if (enabled) throw new NotSupportedException("WP7 owns display modes.");
        }
        public void SetSupportedOrientations(RenderDisplayOrientation orientations)
        {
            if (host is IXnaOrientationHost orientationHost) orientationHost.SupportedOrientations = orientations;
            else if (orientations != RenderDisplayOrientation.Default)
                throw new NotSupportedException("The graphics host does not expose XNA orientation settings.");
        }

        private static Xna.Color ToColor(Color c) => new Xna.Color(c.Red, c.Green, c.Blue, c.Alpha);

        // WindEngine textures and render targets are premultiplied, vertex tints are straight.
        // With One/InverseSourceAlpha a zero output alpha adds RGB and keeps destination alpha.
        private static Xna.Color Tint(int r, int g, int b, int a, bool additive) =>
            new Xna.Color((r * a + 127) / 255, (g * a + 127) / 255, (b * a + 127) / 255, additive ? 0 : a);

        private Texture2D TextureOf(Image image) => ((Surface)RequireDevice(image)).Texture;
        private static Xna.Rectangle Area(Rect r) => new Xna.Rectangle(r.X, r.Y, r.Width, r.Height);

        public override DeviceImage CreateImage(int width, int height)
        {
            ValidateReachSize(width, height);
            return new Surface(this, new Texture2D(graphics, width, height, false, SurfaceFormat.Color));
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            ValidateReachSize(width, height);
            SurfaceFormat native = format switch
            {
                PixelFormat.kPixelFormat_RGB565 => SurfaceFormat.Bgr565,
                PixelFormat.kPixelFormat_RGBA4444 => SurfaceFormat.Bgra4444,
                PixelFormat.kPixelFormat_RGBA5551 => SurfaceFormat.Bgra5551,
                _ => throw new NotSupportedException(format.ToString())
            };
            if (pixels.Length < width * height) throw new ArgumentException(nameof(pixels));
            var words = pixels.Slice(0, width * height).ToArray();
            int shift = native == SurfaceFormat.Bgra4444 ? 4 : native == SurfaceFormat.Bgra5551 ? 1 : 0;
            if (shift != 0)
                for (int i = 0; i < words.Length; i++)
                    words[i] = (ushort)((words[i] >> shift) | (words[i] << (16 - shift)));
            var resource = new Texture2D(graphics, width, height, false, native);
            try { resource.SetData(words); return new Surface(this, resource); }
            catch { resource.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            ValidateReachSize(width, height);
            return new Surface(this, new RenderTarget2D(graphics, width, height, false,
                SurfaceFormat.Color, DepthFormat.Depth16, 0, RenderTargetUsage.PreserveContents));
        }

        DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height)
        {
            ValidateReachSize(width, height);
            const int samples = IMultisampleRenderTargetDriver.SampleCount;
            // The XNA runtime may negotiate fewer samples or a different color format.
            RenderTarget2D result;
            try
            {
                if (!graphics.Adapter.QueryRenderTargetFormat(Xna.Graphics.GraphicsProfile.Reach, SurfaceFormat.Color, DepthFormat.Depth16,
                    samples, out var color, out var depth, out int actual) ||
                    color != SurfaceFormat.Color || depth == DepthFormat.None || actual != samples) return null;
                result = new RenderTarget2D(graphics, width, height, false, color, depth,
                    samples, RenderTargetUsage.PreserveContents);
            }
            catch (NotSupportedException) { return null; }
            catch (ArgumentException) { return null; }
            if (result.MultiSampleCount == samples && result.DepthStencilFormat != DepthFormat.None && result.Format == SurfaceFormat.Color)
                return new Surface(this, result);
            result.Dispose();
            return null;
        }

        private Texture2D ForTransfer(DeviceImage image)
        {
            var resource = TextureOf(image);
            if (resource == target) throw new InvalidOperationException("Unbind the render target before transfer.");
            FlushDraws();
            if (graphics.Textures[0] == resource) graphics.Textures[0] = null;
            return resource;
        }

        protected override void ReadDeviceImage(DeviceImage image, Rect region, int[] data)
        {
            int length = checked(region.Width * region.Height);
            var pixels = data.Length >= length ? data : new int[length];
            var resource = ForTransfer(image);
            if (resource.Format == SurfaceFormat.Color) resource.GetData(0, Area(region), pixels, 0, length);
            else ReadPacked(resource, region, pixels);
            if (pixels != data) Array.Copy(pixels, data, data.Length);
        }

        protected override void WriteDeviceImage(DeviceImage image, Rect region, Array data)
        {
            var resource = ForTransfer(image);
            if (resource.Format is SurfaceFormat.Dxt1 or SurfaceFormat.Dxt3 or SurfaceFormat.Dxt5)
                throw new NotSupportedException("Block-compressed assets are immutable.");
            if (resource.Format != SurfaceFormat.Color) resource = Promote((Surface)image, region);
            if (data is int[] packed)
                resource.SetData(0, Area(region), packed, 0, region.Width * region.Height);
            else
            {
                var rgba = ToRgba(data, region);
                resource.SetData(0, Area(region), rgba, 0, rgba.Length);
            }
        }

        public ValueTask GetImageDataAsync(Image image, int[] data)
        {
            GetImageData(image, data);
            return default;
        }

        public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
        {
            if (disposed) throw new ObjectDisposedException(nameof(XnaGraphicsDriver));
            if ((rasterizerMode != RenderRasterizerMode.Default && rasterizerMode != RenderRasterizerMode.Scissor) ||
                (sortMode != RenderSortMode.Deferred && sortMode != RenderSortMode.Immediate) ||
                (drawMode != (int)DrawMode.Normal && drawMode != (int)DrawMode.Additive &&
                    drawMode != (int)DrawMode.SourceAlphaDestinationAlpha &&
                    drawMode != (int)DrawMode.Multiply && drawMode != (int)DrawMode.Screen))
                throw new NotSupportedException("Unsupported XNA frame state.");
            scissorFrame = rasterizerMode == RenderRasterizerMode.Scissor;
            immediate = sortMode == RenderSortMode.Immediate;
            camera = transform;
            Context.SpriteBatchBegan = true;
        }

        public void FlushDraws()
        {
            if (count == 0) return;
            graphics.BlendState = blending;
            graphics.DepthStencilState = DepthStencilState.None;
            bool clipped = clip.HasValue || scissorFrame;
            graphics.RasterizerState = clipped ? scissor : RasterizerState.CullNone;
            if (clipped) graphics.ScissorRectangle = clip ?? graphics.Viewport.Bounds;
            graphics.SamplerStates[0] = sampling;
            effect.Projection = Xna.Matrix.CreateOrthographicOffCenter(0, ViewportWidth, ViewportHeight, 0, 0, 1);
            effect.Texture = texture;
            effect.CurrentTechnique.Passes[0].Apply();
            graphics.DrawUserPrimitives(PrimitiveType.TriangleList, batch, 0, count / 3);
            if (blending == multiply || blending == destinationAlpha)
            {
                // Multiply RGB never reads destination alpha, so whole batches can share this pass.
                graphics.BlendState = blending == multiply ? overAlpha : squaredAlpha;
                graphics.DrawUserPrimitives(PrimitiveType.TriangleList, batch, 0, count / 3);
            }
            count = 0;
        }

        public void EndFrame()
        {
            try { FlushDraws(); }
            finally { Context.SpriteBatchBegan = false; camera = null; immediate = false; }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            count = 0;
            if (target != null) graphics.SetRenderTarget(null);
            graphics.Textures[0] = null;
            ReleaseMeshes();
            effect.Dispose();
            screen.Dispose();
            multiply.Dispose();
            overAlpha.Dispose();
            destinationAlpha.Dispose();
            squaredAlpha.Dispose();
            scissor.Dispose();
            foreach (var image in new List<Surface>(images)) image.Dispose();
        }
    }
}
