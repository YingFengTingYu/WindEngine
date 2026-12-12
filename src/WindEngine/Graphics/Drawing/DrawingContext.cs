using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Runtime.CompilerServices;
using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Layout;

namespace WindEngine.Graphics.Drawing
{
    /// <summary>Draws to a fixed screen or image target using the current 2D state.</summary>
    public sealed class DrawingContext
    {
        internal GraphicsTarget Target { get; }
        internal DrawingState State { get; } = new();

        internal DrawingContext(RenderContext context)
        {
            Target = new GraphicsTarget(context);
        }

        public RenderContext Context => Target.Context;
        public RenderDevice RenderDevice => Target.Device;
        public RenderTargetBinding Targets => Target.Handle;
        public Image DestImage => Target.Destination;
        public bool Is3DEnabled => Target.Is3D;
        public bool Is3D() => Is3DEnabled;

        /// <summary>Temporarily copies this surface's state and render targets. Dispose the scope after drawing.</summary>
        public GraphicsScope Borrow()
        {
            ObjectDisposedException.ThrowIf(!Target.Active || Context.IsDisposed, this);
            return Context.GraphicsPool.Borrow(Targets, this);
        }

        /// <summary>Returns a retained surface created by RenderContext.CreateGraphics. Do not use it afterward.</summary>
        public void PrepareForReuse() => Context.GraphicsPool.Return(this);

        /// <summary>Resets drawing parameters, including the font and clip, while keeping the surface's targets.</summary>
        public void Reset()
        {
            ObjectDisposedException.ThrowIf(!Target.Active || Context.IsDisposed, this);
            State.Unwind(RenderDevice);
            State.Reset(Target.Bounds);
        }

        public void PushState() => State.Push(Target.Bind());
        public void PopState() => State.Pop(Target);
        public void PushColorMult() => State.PushColor();
        public void PopColorMult() => State.PopColor();

        public float TransX { get => State.Current.TransX; set => State.Current.TransX = value; }
        public float TransY { get => State.Current.TransY; set => State.Current.TransY = value; }
        public float ScaleX { get => State.Current.ScaleX; set => State.Current.ScaleX = value; }
        public float ScaleY { get => State.Current.ScaleY; set => State.Current.ScaleY = value; }
        public float ScaleOrigX { get => State.Current.ScaleOrigX; set => State.Current.ScaleOrigX = value; }
        public float ScaleOrigY { get => State.Current.ScaleOrigY; set => State.Current.ScaleOrigY = value; }
        public FRect ClippingRectangle { get => State.Current.ClippingRectangle; set => State.Current.ClippingRectangle = value; }
        public Font Font { get => State.Current.Font; set => State.Current.Font = value; }
        public DrawMode DrawMode { get => State.Current.DrawMode; set => State.Current.DrawMode = value; }
        public bool ColorizeImages { get => State.Current.ColorizeImages; set => State.Current.ColorizeImages = value; }
        public bool FastStretch { get => State.Current.FastStretch; set => State.Current.FastStretch = value; }
        public bool WriteColoredString { get => State.Current.WriteColoredString; set => State.Current.WriteColoredString = value; }
        public bool LinearBlend { get => State.Current.LinearBlend; set => State.Current.LinearBlend = value; }
        public Color Color { get => State.Current.Color; set => State.SetColor(value); }
        public Color EffectiveColorMult => State.EffectiveColor;

        public void SetFont(Font font) => Font = font;
        public Font GetFont() => Font;
        public void SetColor(Color color) => Color = color;
        public Color GetColor() => Color;
        public void SetDrawMode(DrawMode drawMode) => DrawMode = drawMode;
        public void SetDrawMode(int drawMode) => DrawMode = (DrawMode)drawMode;
        public DrawMode GetDrawMode() => DrawMode;
        public void SetColorizeImages(bool colorizeImages) => ColorizeImages = colorizeImages;
        public bool GetColorizeImages() => ColorizeImages;
        public void SetFastStretch(bool fastStretch) => FastStretch = fastStretch;
        public bool GetFastStretch() => FastStretch;
        public void SetLinearBlend(bool linear) => LinearBlend = linear;
        public bool GetLinearBlend() => LinearBlend;

        public RenderEffect GetEffect(RenderEffectDefinition definition) => Target.Bind().GetEffect(definition);
        public void Clear(Color color) => Target.Clear(color);
        public void ClearClipRect() => ClippingRectangle = Target.Bounds;
        public void SetClipRect(Rect rect) => SetClipRect((FRect)rect);
        public void SetClipRect(FRect rect) => SetClipRect(rect.X, rect.Y, rect.Width, rect.Height);
        public void SetClipRect(double x, double y, double width, double height) =>
            ClippingRectangle = ((FRect)Target.Bounds).Intersection(new FRect(x + TransX, y + TransY, width, height));

        public void ClipRect(Rect rect) => ClipRect((FRect)rect);
        public void ClipRect(FRect rect) => ClipRect(rect.X, rect.Y, rect.Width, rect.Height);
        public void ClipRect(double x, double y, double width, double height) =>
            ClippingRectangle = IntersectClip(x, y, width, height);

        internal FRect IntersectClip(double x, double y, double width, double height) =>
            ClippingRectangle.Intersection(new FRect(x + TransX, y + TransY, width, height));

        public void Translate(int x, int y) => Translate((float)x, y);

        public void Translate(float x, float y)
        {
            this.TransX += x;
            this.TransY += y;
        }

        public void SetScale(float scaleX, float scaleY, float origX, float origY)
        {
            this.ScaleX = scaleX;
            this.ScaleY = scaleY;
            this.ScaleOrigX = origX + this.TransX;
            this.ScaleOrigY = origY + this.TransY;
        }

        public void PushTransform(Transform2D transform)
        {
            if (Context.TransformStack.Count > 0)
            {
                transform = Context.TransformStack.Peek() * transform;
            }

            Context.TransformStack.Push(transform);
            Context.MarkTransformStackChanged();
        }

        public void PopTransform()
        {
            if (Context.TransformStack.Count > Target.TransformBase)
            {
                Context.TransformStack.Pop();
                Context.MarkTransformStackChanged();
            }
        }

        private PrimitiveDrawing Primitives => new(this);
        private ImageDrawing Images => new(this);
        private TexturedGeometry Geometry => new(this);
        private TextDrawing Text => new(this);
        private ColoredTextDrawing ColoredText => new(this);

        public void FillRect(int x, int y, int width, int height) =>
            Primitives.FillRect(x, y, width, height);

        public void FillRect(Rect rect) =>
            Primitives.FillRect(rect);

        /// <summary>Draws a rectangle outline with inclusive right and bottom edges.</summary>
        /// <remarks>
        /// The outermost column is <c>x + width</c> and the outermost row is <c>y + height</c>.
        /// To outline an area of <c>w</c> by <c>h</c> pixels from the same origin,
        /// pass <c>w - 1</c> and <c>h - 1</c> as <paramref name="width"/> and <paramref name="height"/>.
        /// </remarks>
        public void DrawRect(int x, int y, int width, int height) =>
            Primitives.DrawRect(x, y, width, height);

        /// <summary>Draws an outline through the inclusive right and bottom edges of <paramref name="rect"/>.</summary>
        /// <remarks>
        /// The right edge is at <c>rect.X + rect.Width</c> and the bottom edge is at <c>rect.Y + rect.Height</c>.
        /// Use <see cref="DrawRectInside(Rect)"/> to outline the same area as <see cref="FillRect(Rect)"/>.
        /// </remarks>
        public void DrawRect(Rect rect) =>
            Primitives.DrawRect(rect);

        /// <summary>Draws an outline within the pixel bounds used by <see cref="FillRect(Rect)"/>.</summary>
        /// <param name="bounds">The area to outline, with width and height given as pixel counts.</param>
        /// <remarks>Empty bounds are skipped. An area one pixel wide or high is filled once.</remarks>
        public void DrawRectInside(Rect bounds) =>
            Primitives.DrawRectInside(bounds);

        public void ClearRect(int x, int y, int width, int height) =>
            Primitives.ClearRect(x, y, width, height);

        public void ClearRect(Rect rect) =>
            Primitives.ClearRect(rect);

        public void DrawLine(int startXInput, int startYInput, int endXInput, int endYInput) =>
            Primitives.DrawLine(startXInput, startYInput, endXInput, endYInput);

        public void PolyFill(Point[] vertexList, int numVertices, bool convex)
        {
            if (vertexList == null || ClippingRectangle.IsEmpty() || EffectiveColorMult.Alpha == 0) return;
            int count = Math.Min(numVertices, vertexList.Length);
            if (count < 3) return;
            Target.Bind();
            PolygonTessellator.Tessellate(vertexList.AsSpan(0, count), convex, this, static (g, triangles) =>
                g.RenderDevice.BltTriangles(null, triangles, triangles.Length, g.ClippingRectangle, g.EffectiveColorMult,
                    (int)g.DrawMode, g.TransX, g.TransY, true));
        }

        /// <summary>Draw using an explicit matrix; coordinates do not inherit DrawingContext translation.</summary>
        public void BltMatrix(Image image, ref Transform2D transform, FRect clip, Color color, DrawMode drawMode, Rect source) =>
            Images.BltMatrix(image, ref transform, clip, color, drawMode, source);

        public void DrawImageTransformHelper(Image image, ref Transform2D transform, Rect srcRect, float x, float y, bool blend) =>
            Images.DrawImageTransformHelper(image, ref transform, srcRect, x, y, blend);

        public void DrawImage(Image image, int x, int y) =>
            Images.DrawImage(image, x, y);

        public void DrawImage(Image image, int xInput, int yInput, Rect srcRect) =>
            Images.DrawImage(image, xInput, yInput, srcRect);

        public void DrawImage(Image image, Rect destRect, Rect srcRect) =>
            Images.DrawImage(image, destRect, srcRect);

        public void DrawImage(Image image, int x, int y, int stretchedWidth, int stretchedHeight) =>
            Images.DrawImage(image, x, y, stretchedWidth, stretchedHeight);

        public void DrawImageF(Image image, float x, float y) =>
            Images.DrawImageF(image, x, y);

        public void DrawImageF(Image image, float x, float y, Rect srcRect) =>
            Images.DrawImageF(image, x, y, srcRect);

        public void DrawImageMirror(Image image, int x, int y, bool mirror = true) =>
            Images.DrawImageMirror(image, x, y, mirror);

        public void DrawImageMirror(Image image, int x, int y, Rect srcRect, bool mirror = true) =>
            Images.DrawImageMirror(image, x, y, srcRect, mirror);

        public void DrawImageMirror(Image image, Rect destRect, Rect srcRect, bool mirror = true) =>
            Images.DrawImageMirror(image, destRect, srcRect, mirror);

        public void DrawImageRotatedF(Image image, float x, float y, double rot) =>
            Images.DrawImageRotatedF(image, x, y, rot);

        public void DrawImageRotatedF(Image image, float x, float y, double rot, Rect srcRect) =>
            Images.DrawImageRotatedF(image, x, y, rot, srcRect);

        public void DrawImageRotatedF(Image image, float x, float y, double rot, float rotCenterX, float rotCenterY) =>
            Images.DrawImageRotatedF(image, x, y, rot, rotCenterX, rotCenterY);

        public void DrawImageRotatedF(Image image, float x, float y, double rot, float rotCenterX, float rotCenterY, Rect srcRect) =>
            Images.DrawImageRotatedF(image, x, y, rot, rotCenterX, rotCenterY, srcRect);

        public void DrawImageMatrix(Image image, ref Transform2D matrix, Rect srcRect, float x, float y) =>
            Images.DrawImageMatrix(image, ref matrix, srcRect, x, y);

        public void DrawImageTransform(Image image, ref Transform2D transform, float x, float y) =>
            Images.DrawImageTransform(image, ref transform, x, y);

        public void DrawImageCel(Image imageStrip, int x, int y, int cel) =>
            Images.DrawImageCel(imageStrip, x, y, cel);

        public void DrawImageCel(Image imageStrip, Rect destRect, int cel) =>
            Images.DrawImageCel(imageStrip, destRect, cel);

        public void DrawImageCel(Image imageStrip, int x, int y, int celCol, int celRow) =>
            Images.DrawImageCel(imageStrip, x, y, celCol, celRow);

        public void DrawImageCel(Image imageStrip, Rect destRect, int celCol, int celRow) =>
            Images.DrawImageCel(imageStrip, destRect, celCol, celRow);

        public void DrawImageBox(Rect dest, Image componentImage) =>
            Images.DrawImageBox(dest, componentImage);

        public void DrawImageBox(Rect src, Rect dest, Image componentImage) =>
            Images.DrawImageBox(src, dest, componentImage);

        public void DrawTriangleTex(Image texture, TriVertex v1, TriVertex v2, TriVertex v3) =>
            Geometry.DrawTriangleTex(texture, v1, v2, v3);

        public void DrawTrianglesTex(Image texture, TriVertex[] vertices, int numTriangles) =>
            Geometry.DrawTrianglesTex(texture, vertices, numTriangles);

        public void DrawTrianglesTex(Image texture, TriVertex[] vertices, int numTriangles, Color color, DrawMode drawMode, float tx, float ty, bool blend, FRect clipRect) =>
            Geometry.DrawTrianglesTex(texture, vertices, numTriangles, color, drawMode, tx, ty, blend, clipRect);

        public void DrawTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles) =>
            Geometry.DrawTrianglesTex(texture, vertices, numTriangles);

        public void DrawTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend, FRect? clipRectInput) =>
            Geometry.DrawTrianglesTex(texture, vertices, numTriangles, color, drawMode, tx, ty, blend, clipRectInput);

        public void DrawTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend, FRect? clipRect) =>
            Geometry.DrawTexturedQuad(texture, vertices, color, drawMode, tx, ty, blend, clipRect);

        public void DrawTexturedQuad(Image texture, TriVertex[] vertices) =>
            Geometry.DrawTexturedQuad(texture, vertices);

        public void DrawTexturedQuad(Image texture, TriVertex[] vertices, Color color, DrawMode drawMode, float tx, float ty, bool blend, FRect clipRect) =>
            Geometry.DrawTexturedQuad(texture, vertices, color, drawMode, tx, ty, blend, clipRect);

        /// <summary>The matrix origin is the left end of the text baseline.</summary>
        public void DrawStringMatrix(string text, Transform2D transform, Font font = null, Color? color = null) =>
            Text.DrawStringMatrix(text, transform, font, color);

        public void DrawString(string @string, int x, int y) =>
            Text.DrawString(@string, x, y);

        public void DrawStringF(string @string, float x, float y) =>
            Text.DrawStringF(@string, x, y);

        /// <summary>Draw a prepared layout from its top-left origin using the current color.</summary>
        public void DrawText(TextLayout layout, float x, float y) =>
            Text.DrawText(layout, x, y);

        internal void DrawRetainedLayout(TextLayout layout, float x, float y, Color color, bool baselineOrigin,
            float scaleX = 1, float scaleY = 1) =>
            Text.DrawRetainedLayout(layout, x, y, color, baselineOrigin, scaleX, scaleY);

        public void DrawText(VerticalTextLayout layout, float x, float y) =>
            Text.DrawText(layout, x, y);

        public void DrawTextFragment(TextFragment fragment, float x, float y) =>
            Text.DrawTextFragment(fragment, x, y);

        internal void DrawPreparedRun(PreparedTextRun run, float x, float baseline, float scaleX, float scaleY, int layer = -1) =>
            Text.DrawPreparedRun(run, x, baseline, scaleX, scaleY, layer);

        public int WriteString(string @string, int x, int y, int width = -1, int justification = 0, bool drawString = true, int offset = 0, int length = -1, int oldColor = -1) =>
            ColoredText.WriteString(@string, x, y, width, justification, drawString, offset, length, oldColor);

        public int DrawStringColor(string line, int x, int y, int oldColor = -1) =>
            WriteString(line, x, y, -1, -1, oldColor: oldColor);

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing = -1, int justification = -1) =>
            ColoredText.Wrap(rect, line, lineSpacing, justification, true).Height;

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, bool drawString) =>
            ColoredText.Wrap(rect, line, lineSpacing, justification, drawString).Height;

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth) =>
            WriteWordWrapped(rect, line, lineSpacing, justification, ref maxWidth, -1);

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth, int maxChars)
        {
            int lastWidth = 0;
            return WriteWordWrapped(rect, line, lineSpacing, justification, ref maxWidth, maxChars, ref lastWidth);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth, int maxChars, ref int lastWidth)
        {
            int lineCount = 0;
            return WriteWordWrapped(rect, line, lineSpacing, justification, ref maxWidth, maxChars, ref lastWidth, ref lineCount, true);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth, int maxChars,
            ref int lastWidth, ref int lineCount, bool drawString)
        {
            var metrics = ColoredText.Wrap(rect, line, lineSpacing, justification, drawString, maxChars, lastWidth);
            maxWidth = metrics.Width;
            lastWidth = metrics.LastWidth;
            lineCount = metrics.LineBreaks;
            return metrics.Height;
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, int maxWidth, int maxChars, int lastWidth, int lineCount) =>
            WriteWordWrapped(rect, line, lineSpacing, justification, maxWidth, maxChars, lastWidth, lineCount, true);

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, int maxWidth, int maxChars, int lastWidth, int lineCount, bool drawString) =>
            ColoredText.Wrap(rect, line, lineSpacing, justification, drawString, maxChars, lastWidth).Height;

        public int DrawStringWordWrapped(string line, int x, int y, int wrapWidth = 10000000, int lineSpacing = -1, int justification = -1)
        {
            int maxWidth = 0;
            return DrawStringWordWrapped(line, x, y, wrapWidth, lineSpacing, justification, ref maxWidth);
        }

        public int DrawStringWordWrapped(string line, int x, int y, int wrapWidth, int lineSpacing, int justification, ref int maxWidth)
        {
            var metrics = ColoredText.Wrap(new(x, y, wrapWidth, 0), line, lineSpacing, justification, true, baselineOrigin: true);
            maxWidth = metrics.Width;
            return metrics.Height;
        }

        public int GetWordWrappedHeight(int width, string line, int lineSpacing = -1)
        {
            int maxWidth = 0;
            return GetWordWrappedHeight(width, line, lineSpacing, ref maxWidth);
        }

        public int GetWordWrappedHeight(int width, string line, int lineSpacing, ref int maxWidth) =>
            GetWordWrappedHeight(width, line, lineSpacing, ref maxWidth, -1);

        public int GetWordWrappedHeight(int width, string line, int lineSpacing, ref int maxWidth, int maxChars)
        {
            var metrics = ColoredText.Wrap(new(0, 0, width, 0), line, lineSpacing, -1, false, maxChars);
            maxWidth = metrics.Width;
            return metrics.Height;
        }
    }
}
