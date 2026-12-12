using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine;

/// <summary>Geometry after DrawingContext clipping, before device scaling and atlas UV conversion.</summary>
public sealed record DrawCommand(RenderTargetBinding Target, Image Texture, TriVertex[] Vertices,
    Color Tint, DrawMode Mode, float OffsetX, float OffsetY, bool Blend, Transform2D? Transform, bool IsClear);

public sealed class CommandRecorder : RenderDevice
{
    private readonly List<DrawCommand> commands = [];
    public IReadOnlyList<DrawCommand> Commands => commands;
    internal Transform2D? FrameTransform { get; set; }
    public void Reset() => commands.Clear();
    public override void Clear(Color color) => Record(null, [], color, 0, 0, 0, false, true);
    public override void ClearRect(Rect rect) => Record(null,
        [new(rect.X, rect.Y), new(rect.X + rect.Width, rect.Y + rect.Height)], Color.Transparent, 0, 0, 0, false, true);
    public override void FillRect(Rect r, Color color, int mode) =>
        FillRect(new FRect(r.X, r.Y, r.Width, r.Height), color, mode);
    public override void DrawRect(Rect r, Color color, int mode)
    {
        FillRect(new Rect(r.X, r.Y, r.Width + 1, 1), color, mode);
        FillRect(new Rect(r.X, r.Y + r.Height, r.Width + 1, 1), color, mode);
        FillRect(new Rect(r.X, r.Y + 1, 1, r.Height - 1), color, mode);
        FillRect(new Rect(r.X + r.Width, r.Y + 1, 1, r.Height - 1), color, mode);
    }
    public override void DrawLine(double x, double y, double endX, double endY, Color color, int mode, bool antiAlias) =>
        Record(null, [new((float)x, (float)y), new((float)endX, (float)endY)], color, mode, 0, 0, true);
    public override void Blt(Image image, int x, int y, Rect src, Color color, int mode) =>
        Blit(image, x, y, src, color, mode, false);
    public override void BltMirror(Image image, int x, int y, Rect src, Color color, int mode) =>
        Blit(image, x, y, src, color, mode, true);
    private void Blit(Image image, int x, int y, Rect src, Color color, int mode, bool mirror)
    {
        FRect dest = new(x, y, src.Width, src.Height);
        BltStretched(image, dest, src, dest, color, mode, false, mirror);
    }
    protected override void SubmitTriangles(Image texture, Span<InlineArray3<TriVertex>> triangles,
        int count, Color tint, int mode, float tx, float ty, bool blend) =>
        Record(texture, MemoryMarshal.Cast<InlineArray3<TriVertex>, TriVertex>(triangles[..count]), tint, mode, tx, ty, blend);

    private void Record(Image texture, ReadOnlySpan<TriVertex> vertices, Color tint, int mode,
        float tx, float ty, bool blend, bool clear = false) =>
        commands.Add(new(CurrentTargets, texture, vertices.ToArray(), tint, (DrawMode)mode, tx, ty,
            blend, Context.TransformStack.TryPeek(out var transform) ? transform : FrameTransform, clear));
}
