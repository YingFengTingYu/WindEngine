using System;
using System.Collections.Generic;
using System.Text;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    public class GraphicsState
    {
        public RenderContext Context { get; internal set; }
        protected Image StaticImage => Context.WhiteImage;

        public Image DestImage;
        public float TransX;
        public float TransY;
        public float ScaleX;
        public float ScaleY;
        public float ScaleOrigX;
        public float ScaleOrigY;
        public FRect ClippingRectangle;
        public readonly List<Color> ColorMultStack = [];
        public Color EffectiveColorMult;
        public Color Color;
        public Font Font;
        public DrawMode DrawMode;
        public bool ColorizeImages;
        public bool FastStretch;
        public bool WriteColoredString;
        public bool LinearBlend;
        public bool Is3DEnabled;
        public void CopyStateFrom(GraphicsState state)
        {
            Context = state.Context;
            this.TransX = state.TransX;
            this.TransY = state.TransY;
            this.FastStretch = state.FastStretch;
            this.WriteColoredString = state.WriteColoredString;
            this.LinearBlend = state.LinearBlend;
            this.ScaleX = state.ScaleX;
            this.ScaleY = state.ScaleY;
            this.ScaleOrigX = state.ScaleOrigX;
            this.ScaleOrigY = state.ScaleOrigY;
            this.DestImage = state.DestImage;
            this.ClippingRectangle = state.ClippingRectangle;
            this.Font = state.Font;
            this.EffectiveColorMult = state.EffectiveColorMult;
            this.Color = state.Color;
            this.ColorMultStack.Clear();
            this.ColorMultStack.AddRange(state.ColorMultStack);
            this.DrawMode = state.DrawMode;
            this.ColorizeImages = state.ColorizeImages;
            this.Is3DEnabled = state.Is3DEnabled;
        }
    }

    public struct Edge
    {
        public double X;
        public double DX;
        public int PointIndex;
        public int Padding;
        public double NextX;
    }

    public sealed class Graphics3D
    {
        public Graphics Graphics;
        public RenderDevice RenderDevice;
        public HRenderContext RenderContext;
        public Graphics3D(Graphics graphics, RenderDevice renderDevice, HRenderContext renderContext)
        {
            this.Graphics = graphics;
            this.RenderDevice = renderDevice;
            this.RenderContext = renderContext;
        }
    }

    public enum DrawMode
    {
        Normal,
        Additive,
        Multiply,
        Screen,
        SourceAlphaDestinationAlpha
    }

    public class Graphics : GraphicsState
    {
        public RenderDevice RenderDevice;
        public HRenderContext RenderContext;
        public Graphics3D Graphics3D;
        private Comparison<int> comparePolygonVertices;
        public Edge[] PFActiveEdgeList;
        public int PFNumActiveEdges;
        public Point[] PFPoints;
        public int PFNumVertices;
        public Stack<GraphicsState> StateStack = new();
        private Graphics(RenderContext context)
        {
            Context = context;
        }

        private Graphics(Graphics graphics)
        {
            CopyStateFrom(graphics);
            InitRenderInfo(graphics);
        }

        private Graphics(RenderContext context, Image destImage) : this(context)
        {
            Reset();
            this.DestImage = destImage ?? StaticImage;
            ClearClipRect();
            InitRenderInfo(null);
            SetAsCurrentContext();
        }

        public void PrepareForReuse()
        {
            this.RenderDevice?.DeleteContext(this.RenderContext);
            this.RenderContext = HRenderContext.Screen;
            this.Graphics3D = null;
            Context.GraphicsPool.Return(this);
        }

        public void Reset()
        {
            this.TransX = 0;
            this.TransY = 0;
            this.ScaleX = 1f;
            this.ScaleY = 1f;
            this.ScaleOrigX = 0f;
            this.ScaleOrigY = 0f;
            this.FastStretch = false;
            this.WriteColoredString = true;
            this.LinearBlend = false;
            this.RenderDevice = Context.RenderDevice;
            this.RenderContext = HRenderContext.Screen;
            this.Graphics3D = null;
            this.DestImage = StaticImage;
            ClearClipRect();
            InitRenderInfo(null);
            this.Color = Color.White;
            this.EffectiveColorMult = this.Color;
            this.ColorMultStack.Clear();
            PremultiplyColour();
            this.DrawMode = DrawMode.Normal;
            this.ColorizeImages = false;
            this.StateStack.Clear();
        }

        public static Graphics GetNew(Graphics graphics)
        {
            Graphics result = GetNew(graphics.Context);
            result.CopyStateFrom(graphics);
            result.InitRenderInfo(graphics);
            result.SetAsCurrentContext();
            return result;
        }

        public static Graphics GetNew(RenderContext context, Image target = null)
        {
            ArgumentNullException.ThrowIfNull(context);
            Graphics graphics = context.GraphicsPool.Count > 0 ? context.GraphicsPool.Rent() : new Graphics(context);
            graphics.Reset();
            graphics.DestImage = target ?? context.WhiteImage;
            graphics.ClearClipRect();
            graphics.InitRenderInfo(null);
            graphics.SetAsCurrentContext();
            return graphics;
        }

        /// <summary>Draw using an explicit matrix; coordinates do not inherit Graphics translation.</summary>
        public void BltMatrix(Image image, ref Transform2D transform, FRect clip, Color color, DrawMode drawMode, Rect source)
        {
            if (clip.IsEmpty())
            {
                return;
            }

            SetAsCurrentContext();
            this.RenderDevice.BltMatrix(image, 0, 0, ref transform, clip, color, (int)drawMode, source, this.LinearBlend);
        }

        /// <summary>The matrix origin is the left end of the text baseline.</summary>
        public void DrawStringMatrix(string text, Transform2D transform, Font font = null, Color? color = null)
        {
            Font selected = font ?? this.Font ?? throw new InvalidOperationException("No font selected.");
            SetAsCurrentContext();
            selected.DrawStringMatrix(this, transform, text, color ?? this.Color);
        }

        public void DrawImageTransformHelper(Image image, ref Transform2D transform, Rect srcRect, float x, float y, bool blend)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            SetAsCurrentContext();
            this.RenderDevice.BltMatrix(image, x + this.TransX, y + this.TransY, ref transform, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, srcRect, blend);
        }

        public void PushState()
        {
            GraphicsState state = new();
            state.CopyStateFrom(this);
            this.StateStack.Push(state);
            SetAsCurrentContext();
            this.RenderDevice.PushState();
        }

        public void PopState()
        {
            if (this.StateStack.Count > 0)
            {
                GraphicsState state = this.StateStack.Peek();
                CopyStateFrom(state);
                this.StateStack.Pop();
            }

            SetAsCurrentContext();
            this.RenderDevice.PopState();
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
            if (Context.TransformStack.Count > 0)
            {
                Context.TransformStack.Pop();
                Context.MarkTransformStackChanged();
            }
        }

        public void SetFont(Font font)
        {
            this.Font = font;
        }

        public Font GetFont()
        {
            return this.Font;
        }

        public void SetColor(Color color)
        {
            this.Color = color;
            PremultiplyColour();
        }

        public Color GetColor()
        {
            return this.Color;
        }

        public void SetDrawMode(DrawMode drawMode)
        {
            this.DrawMode = drawMode;
        }

        public void SetDrawMode(int drawMode)
        {
            this.DrawMode = (DrawMode)drawMode;
        }

        public DrawMode GetDrawMode()
        {
            return this.DrawMode;
        }

        public void SetColorizeImages(bool colorizeImages)
        {
            this.ColorizeImages = colorizeImages;
        }

        public bool GetColorizeImages()
        {
            return this.ColorizeImages;
        }

        public void SetFastStretch(bool fastStretch)
        {
            this.FastStretch = fastStretch;
        }

        public bool GetFastStretch()
        {
            return this.FastStretch;
        }

        public void SetLinearBlend(bool linear)
        {
            this.LinearBlend = linear;
        }

        public bool GetLinearBlend()
        {
            return this.LinearBlend;
        }

        public void FillRect(int x, int y, int width, int height)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            Color color = PickColor();
            if (color.Alpha == 0)
            {
                return;
            }

            FRect aRect = new(x + this.TransX, y + this.TransY, width, height);
            FRect aDestRect = PrepareRectsForClipping(aRect, this.ClippingRectangle);
            SetAsCurrentContext();
            this.RenderDevice.FillRect(aDestRect, color, (int)this.DrawMode);
        }

        public void FillRect(Rect rect)
        {
            FillRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawRect(int x, int y, int width, int height)
        {
            FillRect(x, y, width + 1, 1);
            FillRect(x, y + height, width + 1, 1);
            FillRect(x, y + 1, 1, height - 1);
            FillRect(x + width, y + 1, 1, height - 1);
        }

        public void DrawRect(Rect rect)
        {
            DrawRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void ClearRect(int x, int y, int width, int height)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            SetAsCurrentContext();
            FRect aRect = new(x + this.TransX, y + this.TransY, width, height);
            FRect aDestRect = PrepareRectsForClipping(aRect, this.ClippingRectangle);
            ClearTargets(default, aDestRect);
        }

        public void ClearRect(Rect rect)
        {
            ClearRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawString(string @string, int x, int y)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            if (this.Font != null)
            {
                this.Font.DrawString(this, x, y, @string, PickColor(), this.ClippingRectangle);
            }
        }

        public void DrawStringF(string @string, float x, float y)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            this.Font?.DrawStringF(this, x, y, @string, PickColor(), this.ClippingRectangle);
        }

        /// <summary>Draw a prepared layout from its top-left origin using the current color.</summary>
        public void DrawText(TextLayout layout, float x, float y)
        {
            ArgumentNullException.ThrowIfNull(layout);
            foreach (var line in layout.Lines)
                foreach (var fragment in line.Fragments)
                    DrawTextFragment(fragment, x, y + line.Baseline);
        }

        public void DrawText(VerticalTextLayout layout, float x, float y)
        {
            ArgumentNullException.ThrowIfNull(layout);
            layout.Font.DrawVertical(this, layout, x, y, PickColor());
        }

        public void DrawTextFragment(TextFragment fragment, float x, float y)
        {
            if (ClippingRectangle.IsEmpty()) return;
            if (fragment.Prepared is { } run && run.Text == fragment.Text && run.RightToLeft == fragment.RightToLeft)
                run.Draw(this, x + fragment.X, y, PickColor());
            else Font?.DrawRun(this, x + fragment.X, y, fragment.Text, PickColor(), ClippingRectangle, fragment.RightToLeft);
        }

        internal void DrawPreparedRun(PreparedTextRun run, float x, float baseline, float scaleX, float scaleY)
        {
            if (!ClippingRectangle.IsEmpty()) run.Draw(this, x, baseline, PickColor(), scaleX, scaleY);
        }

        private bool DrawLineClipHelper(ref double startX, ref double startY, ref double endX, ref double endY)
        {
            double clippedStartX = startX;
            double clippedStartY = startY;
            double clippedEndX = endX;
            double clippedEndY = endY;
            if (clippedStartX > clippedEndX)
            {
                Swap(ref clippedStartX, ref clippedEndX);
                Swap(ref clippedStartY, ref clippedEndY);
            }

            double clipLeft = this.ClippingRectangle.X;
            double clipRight = this.ClippingRectangle.X + this.ClippingRectangle.Width;
            if (clippedStartX < clipLeft)
            {
                if (clippedEndX < clipLeft)
                {
                    return false;
                }

                clippedStartY += (clipLeft - clippedStartX) * ((clippedEndY - clippedStartY) / (clippedEndX - clippedStartX));
                clippedStartX = clipLeft;
            }

            if (clippedEndX >= clipRight)
            {
                if (clippedStartX >= clipRight)
                {
                    return false;
                }

                clippedEndY += (clipRight - clippedEndX) * ((clippedEndY - clippedStartY) / (clippedEndX - clippedStartX));
                clippedEndX = clipRight;
            }

            if (clippedStartY > clippedEndY)
            {
                Swap(ref clippedStartX, ref clippedEndX);
                Swap(ref clippedStartY, ref clippedEndY);
            }

            double clipTop = this.ClippingRectangle.Y;
            double clipBottom = this.ClippingRectangle.Y + this.ClippingRectangle.Height;
            if (clippedStartY < clipTop)
            {
                if (clippedEndY < clipTop)
                {
                    return false;
                }

                clippedStartX += (clipTop - clippedStartY) * ((clippedEndX - clippedStartX) / (clippedEndY - clippedStartY));
                clippedStartY = clipTop;
            }

            if (clippedEndY >= clipBottom)
            {
                if (clippedStartY >= clipBottom)
                {
                    return false;
                }

                clippedEndX += (clipBottom - clippedEndY) * ((clippedEndX - clippedStartX) / (clippedEndY - clippedStartY));
                clippedEndY = clipBottom;
            }

            startX = clippedStartX;
            startY = clippedStartY;
            endX = clippedEndX;
            endY = clippedEndY;
            return true;
        }

        public void DrawLine(int startXInput, int startYInput, int endXInput, int endYInput)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            double startX = startXInput + this.TransX;
            double startY = startYInput + this.TransY;
            double endX = endXInput + this.TransX;
            double endY = endYInput + this.TransY;
            if (!DrawLineClipHelper(ref startX, ref startY, ref endX, ref endY))
            {
                return;
            }

            SetAsCurrentContext();
            this.RenderDevice?.DrawLine(startX, startY, endX, endY, PickColor(), (int)this.DrawMode, false);
        }

        public void PolyFill(Point[] vertexList, int numVertices, bool convex)
        {
            if (this.ClippingRectangle.IsEmpty() || vertexList == null || numVertices < 3)
            {
                return;
            }

            SetAsCurrentContext();
            int vertexCount = Math.Min(numVertices, vertexList.Length);
            if (vertexCount < 3)
            {
                return;
            }

            if (convex && this.RenderDevice.CanFillPoly() && this.RenderDevice.FillPoly(vertexList.AsSpan(0, vertexCount), vertexCount, this.ClippingRectangle, PickColor(), (int)this.DrawMode, this.TransX, this.TransY, true))
            {
                return;
            }

            this.PFNumVertices = vertexCount;
            this.PFPoints = vertexList;
            Span<Edge> edges = vertexCount <= 64 ? stackalloc Edge[vertexCount] : new Edge[vertexCount];
            this.PFNumActiveEdges = 0;
            Span<int> indices = vertexCount <= 128 ? stackalloc int[vertexCount] : new int[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                indices[i] = i;
            }

            indices.Sort(comparePolygonVertices ??= PFCompareInd);
            int clipLeft = (int)Math.Floor(this.ClippingRectangle.X);
            int clipRight = (int)Math.Ceiling(this.ClippingRectangle.X + this.ClippingRectangle.Width) - 1;
            int clipTop = (int)Math.Floor(this.ClippingRectangle.Y);
            int clipBottom = (int)Math.Ceiling(this.ClippingRectangle.Y + this.ClippingRectangle.Height) - 1;
            int startY = Math.Max(clipTop, (int)Math.Ceiling(this.PFPoints[indices[0]].Y - 0.5 + this.TransY));
            int endY = Math.Min(clipBottom, (int)Math.Floor(this.PFPoints[indices[this.PFNumVertices - 1]].Y - 0.5 + this.TransY));
            if (startY > endY)
            {
                this.PFActiveEdgeList = null;
                return;
            }

            const int MaxSpanBatch = 0x2000;
            int spanCount = 0;
            int sortedPointIndex = 0;
            for (int y = startY; y <= endY; y++)
            {
                while (sortedPointIndex < this.PFNumVertices && this.PFPoints[indices[sortedPointIndex]].Y + this.TransY <= y + 0.5)
                {
                    int pointIndex = indices[sortedPointIndex];
                    int previousPointIndex = pointIndex <= 0 ? this.PFNumVertices - 1 : pointIndex - 1;
                    if (this.PFPoints[previousPointIndex].Y + this.TransY > y - 0.5)
                    {
                        if (this.PFPoints[previousPointIndex].Y + this.TransY > y + 0.5)
                        {
                            PFAddActiveEdge(edges, previousPointIndex, y);
                        }
                    }
                    else
                    {
                        PFRemoveActiveEdge(edges, previousPointIndex);
                    }

                    int nextPointIndex = pointIndex >= this.PFNumVertices - 1 ? 0 : pointIndex + 1;
                    if (this.PFPoints[nextPointIndex].Y + this.TransY > y - 0.5)
                    {
                        if (this.PFPoints[nextPointIndex].Y + this.TransY > y + 0.5)
                        {
                            PFAddActiveEdge(edges, pointIndex, y);
                        }
                    }
                    else
                    {
                        PFRemoveActiveEdge(edges, pointIndex);
                    }

                    sortedPointIndex++;
                }

                edges[..this.PFNumActiveEdges].Sort(PFCompareActive);
                for (int i = 0; i + 1 < this.PFNumActiveEdges; i += 2)
                {
                    int x1 = (int)Math.Ceiling(edges[i].X - 0.5);
                    if (x1 < clipLeft)
                    {
                        x1 = clipLeft;
                    }

                    int x2 = (int)Math.Floor(edges[i + 1].X - 0.5);
                    if (x2 > clipRight)
                    {
                        x2 = clipRight;
                    }

                    if (x1 <= x2 && spanCount < MaxSpanBatch)
                    {
                        FRect clippedSpan = new FRect(x1, y, x2 - x1 + 1, 1).Intersection(this.ClippingRectangle);
                        this.RenderDevice.FillRect(clippedSpan, PickColor(), (int)this.DrawMode);
                        spanCount++;
                    }

                    edges[i].X += edges[i].DX;
                    edges[i + 1].X += edges[i + 1].DX;
                }
            }

            this.PFActiveEdgeList = null;
            this.PFNumActiveEdges = 0;
        }

        public void DrawImage(Image image, int x, int y)
        {
            DrawImage(image, x, y, new Rect(0, 0, image.GetWidth(), image.GetHeight()));
        }

        public void DrawImage(Image image, int xInput, int yInput, Rect srcRect)
        {
            if (this.ClippingRectangle.IsEmpty() || srcRect.IsEmpty() || srcRect.X + srcRect.Width > image.GetWidth() || srcRect.Y + srcRect.Height > image.GetHeight())
            {
                return;
            }

            double x = xInput + this.TransX;
            double y = yInput + this.TransY;
            FRect destination = new(this.ScaleOrigX + (x - this.ScaleOrigX) * this.ScaleX, this.ScaleOrigY + (y - this.ScaleOrigY) * this.ScaleY, srcRect.Width * this.ScaleX, srcRect.Height * this.ScaleY);
            SetAsCurrentContext();
            this.RenderDevice.BltStretched(image, destination, srcRect, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, this.FastStretch, false);
        }

        public void DrawImage(Image image, Rect destRect, Rect srcRect)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            FRect destination = new(destRect.X + this.TransX, destRect.Y + this.TransY, destRect.Width, destRect.Height);
            SetAsCurrentContext();
            this.RenderDevice.BltStretched(image, destination, srcRect, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, this.FastStretch, false);
        }

        public void DrawImage(Image image, int x, int y, int stretchedWidth, int stretchedHeight)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            FRect destination = new(x + this.TransX, y + this.TransY, stretchedWidth, stretchedHeight);
            Rect source = new(0, 0, image.Width, image.Height);
            SetAsCurrentContext();
            this.RenderDevice.BltStretched(image, destination, source, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, this.FastStretch, false);
        }

        public void DrawImageF(Image image, float x, float y)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            x += this.TransX;
            y += this.TransY;
            Rect source = new(0, 0, image.Width, image.Height);
            SetAsCurrentContext();
            this.RenderDevice.BltF(image, x, y, source, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode);
        }

        public void DrawImageF(Image image, float x, float y, Rect srcRect)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            x += this.TransX;
            y += this.TransY;
            SetAsCurrentContext();
            this.RenderDevice.BltF(image, x, y, srcRect, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode);
        }

        public void DrawImageMirror(Image image, int x, int y, bool mirror = true)
        {
            DrawImageMirror(image, x, y, new Rect(0, 0, image.Width, image.Height), mirror);
        }

        public void DrawImageMirror(Image image, int x, int y, Rect srcRect, bool mirror = true)
        {
            if (!mirror)
            {
                DrawImage(image, x, y, srcRect);
                return;
            }

            if (this.ClippingRectangle.IsEmpty() || srcRect.IsEmpty() || srcRect.X + srcRect.Width > image.GetWidth() || srcRect.Y + srcRect.Height > image.GetHeight())
            {
                return;
            }

            SetAsCurrentContext();
            this.RenderDevice.BltStretched(image, new FRect(x + this.TransX, y + this.TransY, srcRect.Width, srcRect.Height), srcRect, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, this.FastStretch, true);
        }

        public void DrawImageMirror(Image image, Rect destRect, Rect srcRect, bool mirror = true)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            if (!mirror)
            {
                DrawImage(image, destRect, srcRect);
                return;
            }

            FRect destination = new(destRect.X + this.TransX, destRect.Y + this.TransY, destRect.Width, destRect.Height);
            SetAsCurrentContext();
            this.RenderDevice.BltStretched(image, destination, srcRect, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, this.FastStretch, true);
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot)
        {
            DrawImageRotatedF(image, x, y, rot, new Rect(0, 0, image.GetWidth(), image.GetHeight()));
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot, Rect srcRect)
        {
            int aCenterX = srcRect.Width / 2;
            int aCenterY = srcRect.Height / 2;
            DrawImageRotatedF(image, x, y, rot, aCenterX, aCenterY, srcRect);
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot, float rotCenterX, float rotCenterY)
        {
            DrawImageRotatedF(image, x, y, rot, rotCenterX, rotCenterY, new Rect(0, 0, image.GetWidth(), image.GetHeight()));
        }

        public void DrawImageRotatedF(Image image, float x, float y, double rot, float rotCenterX, float rotCenterY, Rect srcRect)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            x += this.TransX;
            y += this.TransY;
            Rect source = srcRect;
            SetAsCurrentContext();
            this.RenderDevice.BltRotated(image, x, y, source, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, rot, rotCenterX, rotCenterY);
        }

        public void DrawImageMatrix(Image image, ref Transform2D matrix, Rect srcRect, float x, float y)
        {
            if (this.ClippingRectangle.IsEmpty())
            {
                return;
            }

            SetAsCurrentContext();
            this.RenderDevice.BltMatrix(image, x + this.TransX, y + this.TransY, ref matrix, this.ClippingRectangle, TryToGetColor(), (int)this.DrawMode, srcRect, this.LinearBlend);
        }

        public void DrawImageTransform(Image image, ref Transform2D transform, float x, float y)
        {
            Rect srcRect = new(0, 0, image.Width, image.Height);
            DrawImageTransformHelper(image, ref transform, srcRect, x, y, false);
        }

        public void DrawTriangleTex(Image texture, TriVertex v1, TriVertex v2, TriVertex v3)
        {
            InlineArray1<InlineArray3<TriVertex>> tempTriangles = new();
            tempTriangles[0][0] = v1;
            tempTriangles[0][1] = v2;
            tempTriangles[0][2] = v3;
            DrawTrianglesTex(texture, tempTriangles, 1);
        }

        public void DrawTrianglesTex(Image texture, TriVertex[] vertices, int numTriangles)
        {
            InlineArray3<TriVertex>[] triangles = PrepareTriangles(vertices, numTriangles);
            if (triangles.Length == 0)
            {
                return;
            }

            DrawTrianglesTex(texture, triangles, triangles.Length);
        }

        public void DrawTrianglesTex(Image texture, TriVertex[] vertices, int numTriangles, Color color, DrawMode drawMode, float tx, float ty, bool blend, FRect clipRect)
        {
            InlineArray3<TriVertex>[] triangles = PrepareTriangles(vertices, numTriangles);
            if (triangles.Length == 0)
            {
                return;
            }

            DrawTrianglesTex(texture, triangles, triangles.Length, color, (int)drawMode, tx, ty, blend, clipRect);
        }

        public void DrawTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles)
        {
            DrawTrianglesTex(texture, vertices, numTriangles, TryToGetColor(), (int)this.DrawMode, this.TransX, this.TransY, this.LinearBlend, null);
        }

        public void DrawTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend, FRect? clipRectInput)
        {
            FRect clipRect = clipRectInput ?? this.ClippingRectangle;
            if (clipRect.IsEmpty())
            {
                return;
            }

            SetAsCurrentContext();
            this.RenderDevice.BltTriangles(texture, vertices, numTriangles, clipRect, color, drawMode, tx, ty, blend);
        }

        public void DrawTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend, FRect? clipRect)
        {
            FRect actualClipRect = clipRect ?? this.ClippingRectangle;
            if (actualClipRect.IsEmpty() || vertices.Length < 4)
            {
                return;
            }

            SetAsCurrentContext();
            this.RenderDevice.BltTexturedQuad(texture, vertices, actualClipRect, color, drawMode, tx, ty, blend);
        }

        public void DrawTexturedQuad(Image texture, TriVertex[] vertices)
        {
            if (vertices == null || vertices.Length < 4)
            {
                return;
            }

            DrawTexturedQuad(texture, vertices.AsSpan(0, 4), TryToGetColor(), (int)this.DrawMode, this.TransX, this.TransY, this.LinearBlend, null);
        }

        public void DrawTexturedQuad(Image texture, TriVertex[] vertices, Color color, DrawMode drawMode, float tx, float ty, bool blend, FRect clipRect)
        {
            if (vertices == null || vertices.Length < 4)
            {
                return;
            }

            DrawTexturedQuad(texture, vertices.AsSpan(0, 4), color, (int)drawMode, tx, ty, blend, clipRect);
        }

        private static InlineArray3<TriVertex>[] PrepareTriangles(TriVertex[] vertices, int triangleCount)
        {
            if (vertices == null || triangleCount <= 0)
            {
                return [];
            }

            int actualTriangleCount = Math.Min(triangleCount, vertices.Length / 3);
            InlineArray3<TriVertex>[] triangles = new InlineArray3<TriVertex>[actualTriangleCount];
            for (int triangleIndex = 0; triangleIndex < actualTriangleCount; triangleIndex++)
            {
                int vertexIndex = triangleIndex * 3;
                triangles[triangleIndex][0] = vertices[vertexIndex];
                triangles[triangleIndex][1] = vertices[vertexIndex + 1];
                triangles[triangleIndex][2] = vertices[vertexIndex + 2];
            }

            return triangles;
        }

        public void DrawImageCel(Image imageStrip, int x, int y, int cel)
        {
            DrawImageCel(imageStrip, x, y, cel % imageStrip.NumCols, cel / imageStrip.NumCols);
        }

        public void DrawImageCel(Image imageStrip, Rect destRect, int cel)
        {
            DrawImageCel(imageStrip, destRect, cel % imageStrip.NumCols, cel / imageStrip.NumCols);
        }

        public void DrawImageCel(Image imageStrip, int x, int y, int celCol, int celRow)
        {
            if (celRow < 0 || celCol < 0 || celRow >= imageStrip.NumRows || celCol >= imageStrip.NumCols)
            {
                return;
            }

            int cellWidth = imageStrip.Width / imageStrip.NumCols;
            int cellHeight = imageStrip.Height / imageStrip.NumRows;
            Rect sourceRectangle = new(cellWidth * celCol, cellHeight * celRow, cellWidth, cellHeight);
            DrawImage(imageStrip, x, y, sourceRectangle);
        }

        public void DrawImageCel(Image imageStrip, Rect destRect, int celCol, int celRow)
        {
            if (celRow < 0 || celCol < 0 || celRow >= imageStrip.NumRows || celCol >= imageStrip.NumCols)
            {
                return;
            }

            int cellWidth = imageStrip.Width / imageStrip.NumCols;
            int cellHeight = imageStrip.Height / imageStrip.NumRows;
            Rect sourceRectangle = new(cellWidth * celCol, cellHeight * celRow, cellWidth, cellHeight);
            if (cellWidth == destRect.Width && cellHeight == destRect.Height)
            {
                DrawImage(imageStrip, destRect.X, destRect.Y, sourceRectangle);
                return;
            }

            sourceRectangle = new Rect(cellWidth * celCol, cellHeight * celRow, cellWidth, cellHeight);
            DrawImage(imageStrip, destRect, sourceRectangle);
        }

        public void ClearClipRect()
        {
            this.ClippingRectangle = GetFullTargetClipRect(this.DestImage);
        }

        public void SetClipRect(double x, double y, double width, double height)
        {
            Rect fullClipRect = GetFullTargetClipRect(this.DestImage);
            FRect clipRect = new(x + this.TransX, y + this.TransY, width, height);
            this.ClippingRectangle = PrepareRectsForClipping(fullClipRect, clipRect);
        }

        public void SetClipRect(Rect rect)
        {
            SetClipRect((FRect)rect);
        }

        public void SetClipRect(FRect rect)
        {
            SetClipRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void ClipRect(double x, double y, double width, double height)
        {
            FRect clipRect = new(x + this.TransX, y + this.TransY, width, height);
            this.ClippingRectangle = PrepareRectsForClipping(this.ClippingRectangle, clipRect);
        }

        public void ClipRect(Rect rect)
        {
            ClipRect((FRect)rect);
        }

        public void ClipRect(FRect rect)
        {
            ClipRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void Translate(int x, int y)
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

        public void DrawImageBox(Rect dest, Image componentImage)
        {
            DrawImageBox(new Rect(0, 0, componentImage.Width, componentImage.Height), dest, componentImage);
        }

        public void DrawImageBox(Rect src, Rect dest, Image componentImage)
        {
            if (src.Width <= 0 || src.Height <= 0)
            {
                return;
            }

            int cw = src.Width / 3;
            int ch = src.Height / 3;
            int cx = src.X;
            int cy = src.Y;
            int cmw = src.Width - (cw * 2);
            int cmh = src.Height - (ch * 2);
            DrawImage(componentImage, dest.X, dest.Y, new Rect(cx, cy, cw, ch));
            DrawImage(componentImage, dest.X + dest.Width - cw, dest.Y, new Rect(cx + cw + cmw, cy, cw, ch));
            DrawImage(componentImage, dest.X, dest.Y + dest.Height - ch, new Rect(cx, cy + ch + cmh, cw, ch));
            DrawImage(componentImage, dest.X + dest.Width - cw, dest.Y + dest.Height - ch, new Rect(cx + cw + cmw, cy + ch + cmh, cw, ch));
            Graphics aVertClip = GetNew(this);
            aVertClip.ClipRect(dest.X + cw, dest.Y, dest.Width - (cw * 2), dest.Height);
            for (int aCol = 0; aCol < (dest.Width - (cw * 2) + cmw - 1) / cmw; aCol++)
            {
                aVertClip.DrawImage(componentImage, dest.X + cw + (aCol * cmw), dest.Y, new Rect(cx + cw, cy, cmw, ch));
                aVertClip.DrawImage(componentImage, dest.X + cw + (aCol * cmw), dest.Y + dest.Height - ch, new Rect(cx + cw, cy + ch + cmh, cmw, ch));
            }

            aVertClip.PrepareForReuse();
            Graphics aHorzClip = GetNew(this);
            aHorzClip.ClipRect(dest.X, dest.Y + ch, dest.Width, dest.Height - (ch * 2));
            for (int aRow = 0; aRow < (dest.Height - (ch * 2) + cmh - 1) / cmh; aRow++)
            {
                aHorzClip.DrawImage(componentImage, dest.X, dest.Y + ch + (aRow * cmh), new Rect(cx, cy + ch, cw, cmh));
                aHorzClip.DrawImage(componentImage, dest.X + dest.Width - cw, dest.Y + ch + (aRow * cmh), new Rect(cx + cw + cmw, cy + ch, cw, cmh));
            }

            aHorzClip.PrepareForReuse();
            Graphics aMidClip = GetNew(this);
            aMidClip.ClipRect(dest.X + cw, dest.Y + ch, dest.Width - (cw * 2), dest.Height - (ch * 2));
            for (int aCol = 0; aCol < (dest.Width - (cw * 2) + cmw - 1) / cmw; aCol++)
            {
                for (int aRow = 0; aRow < (dest.Height - (ch * 2) + cmh - 1) / cmh; aRow++)
                {
                    aMidClip.DrawImage(componentImage, dest.X + cw + (aCol * cmw), dest.Y + ch + (aRow * cmh), new Rect(cx + cw, cy + ch, cmw, cmh));
                }
            }

            aMidClip.PrepareForReuse();
        }

        public int WriteString(string @string, int x, int y, int width = -1, int justification = 0, bool drawString = true, int offset = 0, int length = -1, int oldColor = -1)
        {
            int end = length < 0 ? @string.Length : (int)Math.Min(@string.Length, (long)offset + length);
            string source = @string[offset..end];
            Color original = GetColor();
            Color reset = oldColor == -1 ? original : new Color(oldColor, original.Alpha);
            var tagged = ReadColoredText(source, -1, reset);
            Font font = GetFont();
            int measured = font.StringWidth(tagged.Text);
            if (!drawString) return measured;
            x += justification switch { 0 => (width - measured) / 2, 1 => width - measured, _ => 0 };
            var paragraph = new BidiText(tagged.Text);
            foreach (var row in TextLineBreaker.Lines(tagged.Text, float.PositiveInfinity, (_, _, _) => 0, wrap: false))
            {
                DrawColoredLine(tagged, paragraph, row.Start, row.End, x, y);
                y += font.GetLineSpacing();
            }
            SetColor(tagged.Colors[^1].Color);
            return measured;
        }

        private sealed record ColoredText(string Text, (int Offset, Color Color)[] Colors, int[] Offsets, int VisibleLimit);

        private ColoredText ReadColoredText(string source, int maxChars, Color reset)
        {
            Color original = GetColor();
            var plain = new StringBuilder(source.Length);
            var colors = new List<(int Offset, Color Color)> { (0, original) };
            int limit = 0;
            for (int i = 0; i < source.Length;)
            {
                if (WriteColoredString && source[i] == '^')
                {
                    if (i + 1 < source.Length && source[i + 1] == '^') i++;
                    else
                    {
                        if (i + 8 > source.Length) break;
                        var tag = source.AsSpan(i + 1, 6);
                        Color tint = reset;
                        if (!tag.SequenceEqual("oldclr"))
                        {
                            int.TryParse(tag, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int rgb);
                            tint = new Color(rgb, original.Alpha);
                        }
                        colors.Add((plain.Length, tint));
                        i += 8;
                        continue;
                    }
                }
                plain.Append(source[i++]);
                if (maxChars < 0 || i <= maxChars) limit = plain.Length;
            }
            string text = plain.ToString();
            if (limit < text.Length)
            {
                int[] stops = UnicodeBreaks.Starts(text);
                int at = Array.BinarySearch(stops, limit);
                if (at < 0) limit = stops[~at - 1];
            }
            return new(text, colors.ToArray(), colors.Select(c => c.Offset).ToArray(), limit);
        }

        private void DrawColoredLine(ColoredText tagged, BidiText paragraph, int from, int to, float x, float y, int hyphenAt = -1)
        {
            float origin = x;
            foreach (var run in paragraph.Line(from, to, hyphenAt: hyphenAt))
            {
                string value = TextLineBreaker.DisplaySlice(tagged.Text, run.Start, run.End, hyphenAt);
                var prepared = Font.PrepareRun(value, run.RightToLeft, x - origin);
                int colorIndex = Array.BinarySearch(tagged.Offsets, run.Start);
                if (colorIndex < 0) colorIndex = ~colorIndex - 1;
                for (int start = run.Start; start < run.End;)
                {
                    while (colorIndex + 1 < tagged.Colors.Length && tagged.Offsets[colorIndex + 1] <= start) colorIndex++;
                    int stop = colorIndex + 1 < tagged.Colors.Length ? Math.Min(run.End, tagged.Offsets[colorIndex + 1]) : run.End;
                    SetColor(tagged.Colors[colorIndex].Color);
                    if (Font is TrueTypeFont shaped)
                        shaped.DrawRunRange(this, x, y, prepared, PickColor(), start - run.Start, stop - run.Start);
                    else
                        DrawStringF(value[(start - run.Start)..(stop - run.Start)], x + Font.MeasureRange(value, 0, start - run.Start), y);
                    start = stop;
                }
                x += prepared.Width + Font.RunSpacing;
            }
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing = -1, int justification = -1)
        {
            int aMaxWidth = 0;
            int aLastWidth = 0;
            int aLineCount = 0;
            return WriteWordWrapped(rect, line, lineSpacing, justification, false, ref aMaxWidth, -1, false, ref aLastWidth, false, ref aLineCount, true);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, bool drawString)
        {
            int aMaxWidth = 0;
            int aLastWidth = 0;
            int aLineCount = 0;
            return WriteWordWrapped(rect, line, lineSpacing, justification, false, ref aMaxWidth, -1, false, ref aLastWidth, false, ref aLineCount, drawString);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth)
        {
            int aLastWidth = 0;
            int aLineCount = 0;
            return WriteWordWrapped(rect, line, lineSpacing, justification, true, ref maxWidth, -1, false, ref aLastWidth, false, ref aLineCount, true);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth, int maxChars)
        {
            int aLastWidth = 0;
            int aLineCount = 0;
            return WriteWordWrapped(rect, line, lineSpacing, justification, true, ref maxWidth, maxChars, false, ref aLastWidth, false, ref aLineCount, true);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth, int maxChars, ref int lastWidth)
        {
            int aLineCount = 0;
            return WriteWordWrapped(rect, line, lineSpacing, justification, true, ref maxWidth, maxChars, true, ref lastWidth, false, ref aLineCount, true);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, ref int maxWidth, int maxChars, ref int lastWidth, ref int lineCount, bool drawString)
        {
            return WriteWordWrapped(rect, line, lineSpacing, justification, true, ref maxWidth, maxChars, true, ref lastWidth, true, ref lineCount, drawString);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, int maxWidth, int maxChars, int lastWidth, int lineCount)
        {
            return WriteWordWrapped(rect, line, lineSpacing, justification, maxWidth, maxChars, lastWidth, lineCount, true);
        }

        public int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, int maxWidth, int maxChars, int lastWidth, int lineCount, bool drawString)
        {
            return WriteWordWrapped(rect, line, lineSpacing, justification, true, ref maxWidth, maxChars, true, ref lastWidth, true, ref lineCount, drawString);
        }

        private int WriteWordWrapped(Rect rect, string line, int lineSpacing, int justification, bool hasMaxWidth, ref int maxWidth, int maxChars, bool hasLastWidth, ref int lastWidth, bool hasLineCount, ref int lineCount, bool drawString)
        {
            Font font = GetFont();
            Color original = GetColor();
            var tagged = ReadColoredText(line, maxChars, original);
            string text = tagged.Text;
            int visibleLimit = tagged.VisibleLimit;
            int indent = hasLastWidth ? lastWidth : 0;
            int spacing = lineSpacing == -1 ? font.GetLineSpacing() : lineSpacing;
            int rows = 0, widest = 0, tail = 0;
            var paragraph = new BidiText(text);
            float Measure(int from, int to, int hyphenAt) => paragraph.Measure(font, from, to, hyphenAt);
            try
            {
                foreach (var row in TextLineBreaker.Lines(text, rect.Width, Measure, firstIndent: indent))
                {
                    if (text.Length == 0 || (row.Start >= visibleLimit && row.Start < text.Length)) break;
                    int end = Math.Min(row.End, visibleLimit);
                    int used = (int)Math.Ceiling(Measure(row.Start, end, row.HyphenAt));
                    int room = rect.Width - indent - used;
                    float x = rect.X + indent + (justification == 1 ? room : justification == 0 ? room / 2 : 0);
                    float y = rect.Y + font.GetAscent() - font.GetAscentPadding() + rows * spacing;
                    if (drawString) DrawColoredLine(tagged, paragraph, row.Start, end, x, y, row.HyphenAt);
                    tail = indent + used;
                    widest = Math.Max(widest, tail);
                    rows++;
                    indent = 0;
                    if (end < row.End) break;
                }
            }
            finally { if (drawString) SetColor(original); }
            if (hasMaxWidth) maxWidth = widest;
            if (hasLastWidth) lastWidth = tail;
            if (hasLineCount) lineCount = Math.Max(0, rows - 1);
            return rows == 0 ? 0 : font.GetHeight() - font.GetAscentPadding() + (rows - 1) * spacing;
        }

        public int DrawStringColor(string line, int x, int y, int oldColor = -1)
        {
            return WriteString(line, x, y, -1, -1, true, 0, -1, oldColor);
        }

        public int DrawStringWordWrapped(string line, int x, int y, int wrapWidth = 10000000, int lineSpacing = -1, int justification = -1)
        {
            int aMaxWidth = 0;
            return DrawStringWordWrapped(line, x, y, wrapWidth, lineSpacing, justification, ref aMaxWidth);
        }

        public int DrawStringWordWrapped(string line, int x, int y, int wrapWidth, int lineSpacing, int justification, ref int maxWidth)
        {
            int aYOffset = this.Font.GetAscent() - this.Font.GetAscentPadding();
            Rect aRect = new(x, y - aYOffset, wrapWidth, 0);
            return WriteWordWrapped(aRect, line, lineSpacing, justification, ref maxWidth);
        }

        public int GetWordWrappedHeight(int width, string line, int lineSpacing = -1)
        {
            int aMaxWidth = 0;
            return GetWordWrappedHeight(width, line, lineSpacing, ref aMaxWidth);
        }

        public int GetWordWrappedHeight(int width, string line, int lineSpacing, ref int maxWidth)
        {
            return GetWordWrappedHeight(width, line, lineSpacing, ref maxWidth, -1);
        }

        public int GetWordWrappedHeight(int width, string line, int lineSpacing, ref int maxWidth, int maxChars)
        {
            Graphics aTestG = GetNew(Context);
            aTestG.SetFont(this.Font);
            int aLastWidth = 0;
            int aLineCount = 0;
            int aHeight = aTestG.WriteWordWrapped(new Rect(0, 0, width, 0), line, lineSpacing, -1, true, ref maxWidth, maxChars, false, ref aLastWidth, false, ref aLineCount, false);
            aTestG.PrepareForReuse();
            return aHeight;
        }

        public bool Is3D()
        {
            return this.Is3DEnabled;
        }

        private void PremultiplyColour()
        {
            if (this.ColorMultStack.Count == 0)
            {
                this.EffectiveColorMult = this.Color;
                return;
            }

            Color stackColor = this.ColorMultStack[^1];
            this.EffectiveColorMult = new Color(Math.Min(255, stackColor.Red * this.Color.Red / 255), Math.Min(255, stackColor.Green * this.Color.Green / 255), Math.Min(255, stackColor.Blue * this.Color.Blue / 255), Math.Min(255, stackColor.Alpha * this.Color.Alpha / 255));
        }

        private Rect GetFullTargetClipRect(Image target)
        {
            bool isScreen = target == null || ReferenceEquals(target, StaticImage);
            int width = isScreen ? Context.ScreenWidth : target.GetWidth();
            int height = isScreen ? Context.ScreenHeight : target.GetHeight();
            Rect bounds = new(-width / 2, -height / 2, width * 2, height * 2);
            if (isScreen && Context.ScreenScales is ScreenScales scales)
            {
                bounds = bounds.Union(scales.LogicalClipBounds);
            }

            return bounds;
        }

        private static FRect PrepareRectsForClipping(FRect source, FRect destination) => source.Intersection(destination);
        private void InitRenderInfo(Graphics sharedGraphics)
        {
            this.Graphics3D = null;
            this.RenderDevice = Context.RenderDevice;
            HRenderContext sharedContext = sharedGraphics?.RenderContext ?? HRenderContext.Screen;
            this.RenderContext = this.DestImage == null || ReferenceEquals(this.DestImage, StaticImage) ? HRenderContext.Screen : this.RenderDevice.CreateContext(this.DestImage, sharedContext);
            this.Is3DEnabled = this.RenderContext.IsScreen || (this.DestImage != null && (this.DestImage.DataLocation & ImageDataLocation.Gpu) != 0);
            if (this.RenderDevice.Get3D())
            {
                this.Graphics3D = new Graphics3D(this, this.RenderDevice, this.RenderContext);
            }
        }

        private void SetAsCurrentContext()
        {
            this.RenderDevice ??= Context.RenderDevice;
            this.RenderDevice.SetCurrentContext(this.RenderContext);
        }

        public void Clear(Color color)
        {
            SetAsCurrentContext();
            ClearTargets(color, null);
        }

        private void ClearTargets(Color color, FRect? area)
        {
            var device = this.RenderDevice;
            if (device == null) return;
            var context = device.GetCurrentContext();
            if (context.TargetCount == 1)
            {
                if (area.HasValue) device.ClearRect(area.Value);
                else device.Clear(color);
                return;
            }
            try
            {
                for (int i = 0; i < context.TargetCount; i++)
                {
                    device.SetCurrentContext(new HRenderContext(context.GetTarget(i)));
                    if (area.HasValue) device.ClearRect(area.Value);
                    else device.Clear(color);
                }
            }
            finally { device.SetCurrentContext(context); }
        }

        public Graphics3D Get3D()
        {
            return this.Graphics3D;
        }

        public RenderEffect GetEffect(RenderEffectDefinition definition)
        {
            SetAsCurrentContext();
            return this.RenderDevice.GetEffect(definition);
        }

        public void PushColorMult()
        {
            this.ColorMultStack.Add(this.EffectiveColorMult);
            PremultiplyColour();
        }

        public void PopColorMult()
        {
            if (this.ColorMultStack.Count != 0)
            {
                this.ColorMultStack.RemoveAt(this.ColorMultStack.Count - 1);
            }

            PremultiplyColour();
        }

        private Color PickColor()
        {
            return this.ColorMultStack.Count == 0 ? this.Color : this.EffectiveColorMult;
        }

        private Color TryToGetColor()
        {
            if (this.ColorMultStack.Count != 0)
            {
                return this.ColorizeImages ? this.EffectiveColorMult : this.ColorMultStack[^1];
            }

            return this.ColorizeImages ? this.Color : Color.White;
        }

        private static void Swap(ref double first, ref double second)
        {
            (first, second) = (second, first);
        }

        private int PFCompareInd(int lhs, int rhs)
        {
            return this.PFPoints[lhs].Y.CompareTo(this.PFPoints[rhs].Y);
        }

        private static int PFCompareActive(Edge lhs, Edge rhs)
        {
            return lhs.X.CompareTo(rhs.X);
        }

        private void PFRemoveActiveEdge(Span<Edge> edges, int pointIndex)
        {
            for (int i = 0; i < this.PFNumActiveEdges; i++)
            {
                if (edges[i].PointIndex != pointIndex)
                {
                    continue;
                }

                this.PFNumActiveEdges--;
                for (int j = i; j < this.PFNumActiveEdges; j++)
                {
                    edges[j] = edges[j + 1];
                }

                return;
            }
        }

        private void PFAddActiveEdge(Span<Edge> edges, int pointIndex, int scanY)
        {
            int nextPointIndex = pointIndex + 1;
            if (nextPointIndex == this.PFNumVertices)
            {
                nextPointIndex = 0;
            }

            Point point = this.PFPoints[pointIndex];
            Point nextPoint = this.PFPoints[nextPointIndex];
            Point lowPoint = point.Y < nextPoint.Y ? point : nextPoint;
            Point highPoint = point.Y < nextPoint.Y ? nextPoint : point;
            if (highPoint.Y == lowPoint.Y)
            {
                return;
            }

            double dx = (highPoint.X - lowPoint.X) / (double)(highPoint.Y - lowPoint.Y);
            edges[this.PFNumActiveEdges++] = new Edge
            {
                DX = dx,
                X = dx * (scanY + 0.5 - lowPoint.Y - this.TransY) + lowPoint.X + this.TransX,
                PointIndex = pointIndex,
                NextX = lowPoint.Y - (1.0 / dx * lowPoint.X)
            };
        }
    }
}
