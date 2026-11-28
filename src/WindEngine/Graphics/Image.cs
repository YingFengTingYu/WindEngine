using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    public enum AnimType
    {
        None,
        Once,
        PingPong,
        Loop
    }

    public class AnimInfo
    {
        public AnimType AnimType;
        public int FrameDelay;
        public int NumCels;
        public List<int> PerFrameDelay = [];
        public List<int> FrameMap = [];
        public int TotalAnimTime;
        public AnimInfo()
        {
            this.AnimType = AnimType.None;
            this.FrameDelay = 1;
            this.NumCels = 1;
            this.TotalAnimTime = 0;
        }

        public void SetPerFrameDelay(int frame, int time)
        {
            if (frame < 0)
            {
                return;
            }

            if (this.PerFrameDelay.Count <= frame)
            {
                while (this.PerFrameDelay.Count <= frame)
                {
                    this.PerFrameDelay.Add(0);
                }
            }

            this.PerFrameDelay[frame] = time;
        }

        public void Compute(int numCels, int beginFrameTime = 0, int endFrameTime = 0)
        {
            this.NumCels = numCels;
            if (this.NumCels <= 0)
            {
                this.NumCels = 1;
            }

            if (this.FrameDelay <= 0)
            {
                this.FrameDelay = 1;
            }

            if (this.AnimType == AnimType.PingPong && this.NumCels > 1 && this.FrameMap.Count == 0)
            {
                this.FrameMap.AddRange(new int[numCels * 2 - 2]);
                int index = 0;
                for (int i = 0; i < numCels; i++)
                {
                    this.FrameMap[index++] = i;
                }

                for (int i = numCels - 2; i >= 1; i--)
                {
                    this.FrameMap[index++] = i;
                }
            }

            if (this.FrameMap.Count != 0)
            {
                this.NumCels = this.FrameMap.Count;
            }

            if (beginFrameTime > 0)
            {
                SetPerFrameDelay(0, beginFrameTime);
            }

            if (endFrameTime > 0)
            {
                SetPerFrameDelay(this.NumCels - 1, endFrameTime);
            }

            if (this.PerFrameDelay.Count != 0)
            {
                this.TotalAnimTime = 0;
                while (this.PerFrameDelay.Count < this.NumCels)
                {
                    this.PerFrameDelay.Add(0);
                }

                if (this.PerFrameDelay.Count > this.NumCels)
                {
                    this.PerFrameDelay.RemoveRange(this.NumCels, this.PerFrameDelay.Count - this.NumCels);
                }

                for (int i = 0; i < this.NumCels; i++)
                {
                    if (this.PerFrameDelay[i] <= 0)
                    {
                        this.PerFrameDelay[i] = this.FrameDelay;
                    }

                    this.TotalAnimTime += this.PerFrameDelay[i];
                }
            }
            else
            {
                this.TotalAnimTime = this.FrameDelay * this.NumCels;
            }

            if (this.FrameMap.Count != 0)
            {
                while (this.FrameMap.Count < this.NumCels)
                {
                    this.FrameMap.Add(0);
                }

                if (this.FrameMap.Count > this.NumCels)
                {
                    this.FrameMap.RemoveRange(this.NumCels, this.FrameMap.Count - this.NumCels);
                }
            }
        }

        private int GetMappedFrame(int frame)
        {
            if (this.NumCels <= 0)
            {
                return 0;
            }

            if (frame < 0)
            {
                frame = 0;
            }

            int frameCount = this.FrameMap.Count == 0 ? this.NumCels : this.FrameMap.Count;
            if (frameCount <= 0)
            {
                return 0;
            }

            if (frame >= frameCount)
            {
                frame = frameCount - 1;
            }

            return this.FrameMap.Count == 0 ? frame : this.FrameMap[frame];
        }

        public int GetPerFrameCel(int time)
        {
            if (this.NumCels <= 0)
            {
                return 0;
            }

            int frameCount = Math.Min(this.NumCels, this.PerFrameDelay.Count);
            for (int i = 0; i < frameCount; i++)
            {
                time -= this.PerFrameDelay[i];
                if (time < 0)
                {
                    return i;
                }
            }

            return frameCount > 0 ? frameCount - 1 : 0;
        }

        public int GetCel(int time)
        {
            if (this.NumCels <= 0)
            {
                return 0;
            }

            if (this.FrameDelay <= 0)
            {
                this.FrameDelay = 1;
            }

            if (this.TotalAnimTime <= 0)
            {
                this.TotalAnimTime = this.FrameDelay * this.NumCels;
            }

            if (this.AnimType == AnimType.Once && time >= this.TotalAnimTime)
            {
                return GetMappedFrame(this.NumCels - 1);
            }

            time %= this.TotalAnimTime;
            if (time < 0)
            {
                time += this.TotalAnimTime;
            }

            int aFrame;
            if (this.PerFrameDelay.Count != 0)
            {
                aFrame = GetPerFrameCel(time);
            }
            else
            {
                aFrame = time / this.FrameDelay % this.NumCels;
            }

            return GetMappedFrame(aFrame);
        }
    }

    public class Image
    {
        public int Flags;
        public string FilePath;
        public int Width;
        public int Height;
        public int NumRows;
        public int NumCols;
        public AnimInfo AnimInfo;
        public float InvScale;
        public int MaxS;
        public int MaxT;
        public Point Offset;
        private Image parentImage;
        public int S;
        public int T;
        public Image()
        {
            this.Flags = 0;
            this.Width = 0;
            this.Height = 0;
            this.NumRows = 1;
            this.NumCols = 1;
            this.AnimInfo = null;
            this.parentImage = null;
            this.S = this.T = 0;
            this.MaxS = this.MaxT = 0;
            this.InvScale = 1f;
            this.Offset = new Point(0, 0);
        }

        protected Image(int width, int height) : this()
        {
            Reset(width, height);
        }

        public Image(Image parent, int s, int t, int width, int height)
        {
            this.Flags = 0;
            this.NumRows = 1;
            this.NumCols = 1;
            this.AnimInfo = null;
            this.parentImage = parent;
            this.S = s;
            this.T = t;
            this.MaxS = s + width;
            this.MaxT = t + height;
            this.Width = width;
            this.Height = height;
            this.InvScale = parent.InvScale;
            this.Offset = new Point(0, 0);
        }

        public virtual ImageDataLocation DataLocation => this.parentImage?.DataLocation ?? ImageDataLocation.None;
        public virtual bool IsDisposed => false;
        public virtual int TextureWidth => this.parentImage?.TextureWidth ?? this.Width;
        public virtual int TextureHeight => this.parentImage?.TextureHeight ?? this.Height;
        public Image ParentImage => this.parentImage;
        internal void ReplaceParent(Image parent) => parentImage = parent;
        public bool InAtlas => this.parentImage != null;

        public virtual Image GetRenderSource()
        {
            return this.parentImage?.GetRenderSource() ?? this;
        }

        public Graphics GetGraphics(RenderContext context)
        {
            return context.CreateGraphics(this);
        }

        public int GetCelCount()
        {
            return this.NumCols * this.NumRows;
        }

        public int GetWidth()
        {
            return this.Width;
        }

        public int GetHeight()
        {
            return this.Height;
        }

        public int GetCelWidth()
        {
            return this.NumCols == 0 ? 0 : this.Width / this.NumCols;
        }

        public int GetCelHeight()
        {
            return this.NumRows == 0 ? 0 : this.Height / this.NumRows;
        }

        public int GetAnimCel(int time)
        {
            if (this.AnimInfo == null)
            {
                return 0;
            }

            return this.AnimInfo.GetCel(time);
        }

        public Rect GetAnimCelRect(int time)
        {
            return GetCelRect(GetAnimCel(time));
        }

        public Rect GetCelRect(int cel)
        {
            if (this.NumCols <= 0 || this.NumRows <= 0)
            {
                return Rect.Empty;
            }

            int celWidth = GetCelWidth();
            int celHeight = GetCelHeight();
            int cellX = cel % this.NumCols * celWidth;
            int cellY = cel / this.NumCols * celHeight;
            return new Rect(cellX, cellY, celWidth, celHeight);
        }

        public Rect GetCelRect(int col, int row)
        {
            int celWidth = GetCelWidth();
            int celHeight = GetCelHeight();
            int cellX = col * celWidth;
            int cellY = row * celHeight;
            return new Rect(cellX, cellY, celWidth, celHeight);
        }

        protected void Reset(int width, int height)
        {
            this.NumRows = 1;
            this.NumCols = 1;
            this.AnimInfo = null;
            this.parentImage = null;
            this.S = 0;
            this.T = 0;
            this.Width = width;
            this.Height = height;
            this.MaxS = width;
            this.MaxT = height;
            this.InvScale = 1.0f;
            this.Offset = new Point(0, 0);
        }

        public static Image FromMemory(RenderContext context, ushort[] info, int width, int height)
        {
            return context.GraphicsDriver.CreateImage(info, width, height, PixelFormat.kPixelFormat_RGB565);
        }

        public virtual void SetInvScale(float invScale)
        {
            if (invScale <= 0f)
            {
                invScale = 1.0f;
            }

            int actualWidth = this.MaxS > this.S ? this.MaxS - this.S : this.Width;
            int actualHeight = this.MaxT > this.T ? this.MaxT - this.T : this.Height;
            this.Width = (int)(actualWidth / invScale);
            this.Height = (int)(actualHeight / invScale);
            this.InvScale = invScale;
        }

        public virtual void Dispose()
        {
        }

        public virtual bool PolyFill3D(ReadOnlySpan<Point> vertices, int numVertices, Rect? clipRect, Color color, int drawMode, int tx, int ty, bool convex)
        {
            return false;
        }

        public virtual void FillRect(Rect rect, Color color, int drawMode)
        {
        }

        public virtual void ClearRect(Rect rect)
        {
        }

        public virtual void DrawRect(Rect rect, Color color, int drawMode)
        {
            FillRect(new Rect(rect.X, rect.Y, rect.Width + 1, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + rect.Height, rect.Width + 1, 1), color, drawMode);
            FillRect(new Rect(rect.X, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
            FillRect(new Rect(rect.X + rect.Width, rect.Y + 1, 1, rect.Height - 1), color, drawMode);
        }

        public virtual void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode)
        {
        }

        public virtual void DrawLineAA(double startX, double startY, double endX, double endY, Color color, int drawMode)
        {
        }

        public virtual void FillScanLines(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode)
        {
            int count = Math.Min(spanCount, spans.Length);
            for (int i = 0; i < count; i++)
            {
                ImageSpan span = spans[i];
                FillRect(new Rect(span.X, span.Y, span.Width, 1), color, drawMode);
            }
        }

        public virtual void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode, ReadOnlySpan<byte> coverage, int coverX, int coverY, int coverWidth, int coverHeight)
        {
            FillScanLines(spans, spanCount, color, drawMode);
        }

        public virtual void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
        }

        public virtual void BltF(Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode)
        {
        }

        public virtual void BltRotated(Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode, double rot, float rotCenterX, float rotCenterY)
        {
        }

        public virtual void StretchBlt(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
        {
        }

        public virtual void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            Blt(image, x, y, srcRect, color, drawMode);
        }

        public virtual void StretchBltMirror(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
        {
            StretchBlt(image, destRect, srcRect, clipRect, color, drawMode, fastStretch);
        }

        public virtual void BltMatrix(Image image, float x, float y, ref Transform2D matrix, Rect clipRect, Color color, int drawMode, Rect srcRect, bool blend)
        {
        }

        public virtual void BltTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Rect clipRect, Color color, int drawMode, float tx, float ty, bool blend)
        {
        }

        public static void AdjustTriangleTextureCoordinates(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles)
        {
            Image renderSource = texture.GetRenderSource();
            int textureWidth = renderSource.TextureWidth;
            int textureHeight = renderSource.TextureHeight;
            if (textureWidth <= 0 || textureHeight <= 0)
            {
                return;
            }

            float sourceWidth = texture.GetWidth() * texture.InvScale;
            float sourceHeight = texture.GetHeight() * texture.InvScale;
            for (int i = 0; i < numTriangles; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    vertices[i][j].U = (vertices[i][j].U * sourceWidth + texture.S) / textureWidth;
                    vertices[i][j].V = (vertices[i][j].V * sourceHeight + texture.T) / textureHeight;
                }
            }
        }

        public static void AdjustTextureCoordinates(Image texture, Span<TriVertex> vertices)
        {
            Image renderSource = texture.GetRenderSource();
            int textureWidth = renderSource.TextureWidth;
            int textureHeight = renderSource.TextureHeight;
            if (textureWidth <= 0 || textureHeight <= 0)
            {
                return;
            }

            float sourceWidth = texture.GetWidth() * texture.InvScale;
            float sourceHeight = texture.GetHeight() * texture.InvScale;
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i].U = (vertices[i].U * sourceWidth + texture.S) / textureWidth;
                vertices[i].V = (vertices[i].V * sourceHeight + texture.T) / textureHeight;
            }
        }

        protected static bool ClipStretchBlt(ref Rect source, ref Rect destination, Rect clip, bool mirror)
        {
            if (source.Width <= 0 || source.Height <= 0 || destination.Width == 0 || destination.Height == 0)
            {
                return false;
            }

            Rect originalDestination = destination;
            Rect clippedDestination = destination.Intersection(clip);
            if (clippedDestination.Width <= 0 || clippedDestination.Height <= 0)
            {
                return false;
            }

            double scaleX = source.Width / (double)originalDestination.Width;
            double scaleY = source.Height / (double)originalDestination.Height;
            int leftClip = clippedDestination.X - originalDestination.X;
            int topClip = clippedDestination.Y - originalDestination.Y;
            int rightClip = (originalDestination.X + originalDestination.Width) - (clippedDestination.X + clippedDestination.Width);
            int bottomClip = (originalDestination.Y + originalDestination.Height) - (clippedDestination.Y + clippedDestination.Height);
            int srcLeftClip = (int)(leftClip * scaleX);
            int srcTopClip = (int)(topClip * scaleY);
            int srcRightClip = (int)(rightClip * scaleX);
            int srcBottomClip = (int)(bottomClip * scaleY);
            source.X += mirror ? srcRightClip : srcLeftClip;
            source.Y += srcTopClip;
            source.Width -= srcLeftClip + srcRightClip;
            source.Height -= srcTopClip + srcBottomClip;
            destination = clippedDestination;
            return source.Width > 0 && source.Height > 0;
        }
    }

    public struct ImageSpan
    {
        public int Y;
        public int X;
        public int Width;
    }
}
