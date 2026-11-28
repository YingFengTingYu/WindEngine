using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;
using U = UnityEngine;

[assembly: InternalsVisibleTo("WindEngine.Platforms.Unity.Editor")]

namespace WindEngine.Platforms.Unity;

internal sealed class UnityRenderDevice : RenderDevice, IDisposable
{
    private const int Replace = -1;
    private readonly UnityGraphicsDriver driver;
    private readonly Shader standard;
    private readonly Mesh mesh = new Mesh { name = "WindEngine 2D batch" };
    private readonly CommandBuffer commands = new CommandBuffer { name = "WindEngine 2D" };
    private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    private readonly Dictionary<(Shader, int), Material> materials = new();
    private readonly ConditionalWeakTable<RenderEffectPass, Shader> effects = new();
    private readonly List<U.Vector3> positions = new(1536);
    private readonly List<U.Vector2> coordinates = new(1536);
    private readonly List<Color32> colors = new(1536);
    private readonly List<int> indices = new(1536);
    private readonly U.Vector4[] constants = new U.Vector4[RenderEffectParameterSnapshot.Capacity / 4];
    private Shader effect;
    private Texture batchTexture;
    private int batchMode;
    private static readonly int MainTexture = Shader.PropertyToID("_MainTex");
    private static readonly int Projection = Shader.PropertyToID("_WindProjection");
    private static readonly int Constants = Shader.PropertyToID("_WindConstants");
    public RenderTexture Target => CurrentImage == null ? driver.ScreenTarget : (RenderTexture)UnityGraphicsDriver.TextureOf(CurrentImage);

    public UnityRenderDevice(UnityGraphicsDriver driver)
    {
        this.driver = driver;
        standard = U.Resources.Load<Shader>("WindEngine/Batch");
        if (!standard || !standard.isSupported) throw new NotSupportedException("WindEngine/Batch shader is unavailable.");
        mesh.MarkDynamic();
    }
    public override bool Get3D() => true;
    public override bool SupportsRenderEffects => true;
    public override string RenderEffectBackend => "unity";
    protected override RenderEffect CreateRenderEffect(RenderEffectDefinition definition)
    {
        var result = base.CreateRenderEffect(definition);
        if (result.GetCurrentTechniqueName().Length != 0) return result;
        result.Dispose();
        throw new NotSupportedException($"No supported Unity Shader for '{definition.WindFx.Name}'. Expected Resources/WindEngine/Effects/<effect>/<technique>/<pass>.shader.");
    }
    internal override RenderEffectPass CompileRenderEffectPass(RenderEffectDefinition definition, WindFxTechnique technique, WindFxPass pass)
    {
        if (pass.Shaders.Count == 0) return base.CompileRenderEffectPass(definition, technique, pass);
        var path = EffectShaderPath(definition.WindFx, technique, pass);
        var shader = U.Resources.Load<Shader>(path);
        if (!shader || !shader.isSupported) return new UnsupportedRenderEffectPass(pass, null, null);
        var compiled = new DeviceRenderEffectPass(pass, null, null);
        effects.Add(compiled, shader);
        return compiled;
    }
    internal static string EffectShaderPath(WindFxDocument effect, WindFxTechnique technique, WindFxPass pass)
        => $"WindEngine/Effects/{effect.Name}/{technique.Name}/{pass.Name}";
    protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, HRenderContext context)
    {
        Flush();
        effect = pass != null && effects.TryGetValue(pass, out var shader) ? shader : null;
        for (int i = 0; i < constants.Length; i++)
            constants[i] = new U.Vector4(parameters[4 * i], parameters[4 * i + 1], parameters[4 * i + 2], parameters[4 * i + 3]);
    }
    public override void SetCurrentContext(HRenderContext context)
    {
        if (context == GetCurrentContext()) return;
        Flush();
        if (!context.IsScreen && UnityGraphicsDriver.TextureOf(context.Image) is not RenderTexture)
            throw new InvalidOperationException("Use CreateRenderTarget for an offscreen drawing surface.");
        base.SetCurrentContext(context);
    }
    public override void Clear(Color color)
    {
        Flush();
        commands.SetRenderTarget(Target);
        commands.ClearRenderTarget(false, true, new Color32((byte)color.Red, (byte)color.Green, (byte)color.Blue, (byte)color.Alpha));
        Execute();
    }
    public override void ClearRect(Rect rect) => Solid(rect, Color.Transparent, Replace);
    public override void FillRect(Rect rect, Color color, int mode) => Solid(rect, color, mode);
    private void Solid(Rect rect, Color color, int mode)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        FillQuad(rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height, color, mode);
    }
    private void FillQuad(float x0, float y0, float x1, float y1, Color color, int mode)
    {
        Span<TriVertex> quad = stackalloc TriVertex[4] { new(x0, y0), new(x1, y0), new(x0, y1), new(x1, y1) };
        SubmitTexturedQuad(null, quad, color, mode, 0, 0, true);
    }
    public override void DrawRect(Rect r, Color c, int mode)
    {
        Solid(new Rect(r.X, r.Y, r.Width + 1, 1), c, mode);
        Solid(new Rect(r.X, r.Y + r.Height, r.Width + 1, 1), c, mode);
        Solid(new Rect(r.X, r.Y + 1, 1, r.Height - 1), c, mode);
        Solid(new Rect(r.X + r.Width, r.Y + 1, 1, r.Height - 1), c, mode);
    }
    public override void DrawLine(double x0, double y0, double x1, double y1, Color color, int mode, bool antiAlias)
    {
        float dx = (float)(x1 - x0), dy = (float)(y1 - y0), length = MathF.Sqrt(dx * dx + dy * dy);
        if (length == 0) { FillQuad((float)x0, (float)y0, (float)x0 + 1, (float)y0 + 1, color, mode); return; }
        float nx = -dy / (2 * length), ny = dx / (2 * length);
        Span<TriVertex> quad = stackalloc TriVertex[4] {
            new((float)x0+nx,(float)y0+ny), new((float)x1+nx,(float)y1+ny),
            new((float)x0-nx,(float)y0-ny), new((float)x1-nx,(float)y1-ny) };
        SubmitTexturedQuad(null, quad, color, mode, 0, 0, true);
    }
    public override void FillScanLines(ReadOnlySpan<ImageSpan> spans, int count, Color color, int mode)
    {
        foreach (var s in spans[..Math.Min(count, spans.Length)]) Solid(new Rect(s.X, s.Y, s.Width, 1), color, mode);
    }
    public override void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int count, Color color, int mode,
        ReadOnlySpan<byte> coverage, int x, int y, int width, int height)
    {
        foreach (var s in spans[..Math.Min(count, spans.Length)])
        {
            if (s.Y < y || s.Y >= y + height) continue;
            for (int p = Math.Max(s.X, x); p < Math.Min(s.X + s.Width, x + width); p++)
            {
                var c = color;
                c.Alpha = c.Alpha * coverage[(s.Y - y) * width + p - x] / 255;
                Solid(new Rect(p, s.Y, 1, 1), c, mode);
            }
        }
    }
    public override void Blt(Image image, int x, int y, Rect src, Color color, int mode) => Blit(image, x, y, src, color, mode, false);
    public override void BltMirror(Image image, int x, int y, Rect src, Color color, int mode) => Blit(image, x, y, src, color, mode, true);
    private void Blit(Image image, int x, int y, Rect src, Color color, int mode, bool mirror)
    {
        var dest = new FRect(x, y, src.Width, src.Height);
        BltStretched(image, dest, src, dest, color, mode, false, mirror);
    }
    private void Select(Image image, int mode, int required)
    {
        var texture = image == null ? Texture2D.whiteTexture : UnityGraphicsDriver.TextureOf(image);
        if (texture == Target) throw new InvalidOperationException("A render target cannot sample itself.");
        if (texture != batchTexture || mode != batchMode || positions.Count + required > 32760) Flush();
        batchTexture = texture;
        batchMode = mode;
    }
    private void Add(TriVertex v, uint tint, float dx, float dy)
    {
        var p = new Vector2(v.X + dx, v.Y + dy);
        if (Context.TransformStack.TryPeek(out var transform)) p = transform.Transform(p);
        if (CurrentImage == null)
        {
            var scale = Context.ScreenScales;
            p.X = scale.TransX + p.X * scale.ScaleRatioX;
            p.Y = scale.TransY + p.Y * scale.ScaleRatioY;
        }
        positions.Add(new U.Vector3(p.X, p.Y, 0));
        coordinates.Add(new U.Vector2(v.U, batchTexture is RenderTexture ? 1 - v.V : v.V));
        uint c = v.Color == 0 ? tint : v.Color;
        uint a = c >> 24;
        colors.Add(new Color32((byte)(((c >> 16) & 255) * a / 255), (byte)(((c >> 8) & 255) * a / 255), (byte)((c & 255) * a / 255),
            batchMode == (int)DrawMode.Additive ? (byte)0 : (byte)a));
    }
    protected override void SubmitTriangles(Image image, Span<InlineArray3<TriVertex>> vertices, int count, Color color, int mode, float dx, float dy, bool blend)
    {
        if (image != null) Image.AdjustTriangleTextureCoordinates(image, vertices, count);
        uint tint = color.ToInt();
        for (int i = 0; i < count; i++)
        {
            Select(image, mode, 3);
            for (int j = 0; j < 3; j++) { indices.Add(positions.Count); Add(vertices[i][j], tint, dx, dy); }
        }
    }
    protected override void SubmitTexturedQuad(Image image, Span<TriVertex> vertices, Color color, int mode, float dx, float dy, bool blend)
    {
        if (image != null) Image.AdjustTextureCoordinates(image, vertices[..4]);
        Select(image, mode, 4);
        int b = positions.Count;
        uint tint = color.ToInt();
        for (int i = 0; i < 4; i++) Add(vertices[i], tint, dx, dy);
        indices.Add(b); indices.Add(b + 1); indices.Add(b + 2); indices.Add(b + 1); indices.Add(b + 3); indices.Add(b + 2);
    }
    private Material GetMaterial(Shader shader, int mode)
    {
        if (materials.TryGetValue((shader, mode), out var material)) return material;
        material = new Material(shader);
        var src = mode == (int)DrawMode.Multiply ? BlendMode.DstColor : BlendMode.One;
        var dst = mode switch
        {
            Replace => BlendMode.Zero,
            (int)DrawMode.Screen => BlendMode.OneMinusSrcColor,
            (int)DrawMode.SourceAlphaDestinationAlpha => BlendMode.DstAlpha,
            _ => BlendMode.OneMinusSrcAlpha
        };
        material.SetInt("_WindSrc", (int)src); material.SetInt("_WindDst", (int)dst);
        material.SetInt("_WindSrcA", (int)(mode == (int)DrawMode.SourceAlphaDestinationAlpha ? BlendMode.SrcAlpha : BlendMode.One));
        material.SetInt("_WindDstA", (int)(mode == Replace ? BlendMode.Zero : mode == (int)DrawMode.SourceAlphaDestinationAlpha ? BlendMode.DstAlpha : BlendMode.OneMinusSrcAlpha));
        materials.Add((shader, mode), material);
        return material;
    }
    public void Flush()
    {
        if (indices.Count == 0) return;
        mesh.Clear(false);
        mesh.SetVertices(positions); mesh.SetUVs(0, coordinates); mesh.SetColors(colors);
        mesh.SetTriangles(indices, 0, false);
        var target = Target;
        properties.SetTexture(MainTexture, batchTexture);
        var projection = Matrix4x4.Ortho(0, target.width, target.height, 0, -1, 1);
        properties.SetMatrix(Projection, GL.GetGPUProjectionMatrix(projection, true));
        if (effect) properties.SetVectorArray(Constants, constants);
        commands.SetRenderTarget(target);
        commands.DrawMesh(mesh, Matrix4x4.identity, GetMaterial(batchMode == Replace || !effect ? standard : effect, batchMode), 0, 0, properties);
        Execute();
        positions.Clear(); coordinates.Clear(); colors.Clear(); indices.Clear();
    }
    private void Execute() { U.Graphics.ExecuteCommandBuffer(commands); commands.Clear(); }
    public void Dispose()
    {
        commands.Release();
        U.Object.Destroy(mesh);
        foreach (var material in materials.Values) U.Object.Destroy(material);
        materials.Clear();
    }
}
