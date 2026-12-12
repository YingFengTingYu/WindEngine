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

    public class Image : IDisposable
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

        protected internal Image(Image parent, int s, int t, int width, int height)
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
        public virtual bool IsDisposed => parentImage?.IsDisposed == true;
        internal int TextureX => S + (parentImage?.TextureX ?? 0);
        internal int TextureY => T + (parentImage?.TextureY ?? 0);
        public virtual int TextureWidth => this.parentImage?.TextureWidth ?? this.Width;
        public virtual int TextureHeight => this.parentImage?.TextureHeight ?? this.Height;
        public Image ParentImage => this.parentImage;
        internal void ReplaceParent(Image parent) => parentImage = parent;
        public bool InAtlas => this.parentImage != null;

        public virtual Image GetRenderSource()
        {
            return this.parentImage?.GetRenderSource() ?? this;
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
                    vertices[i][j].U = (vertices[i][j].U * sourceWidth + texture.TextureX) / textureWidth;
                    vertices[i][j].V = (vertices[i][j].V * sourceHeight + texture.TextureY) / textureHeight;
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
                vertices[i].U = (vertices[i].U * sourceWidth + texture.TextureX) / textureWidth;
                vertices[i].V = (vertices[i].V * sourceHeight + texture.TextureY) / textureHeight;
            }
        }
    }

    /// <summary>A non-owning region. Coordinates are relative to the parent in physical texels.</summary>
    public sealed class ImageView : Image
    {
        public ImageView(Image parent, int x, int y, int width, int height) : base(parent, x, y, width, height)
        {
            ObjectDisposedException.ThrowIf(parent.IsDisposed, parent);
            if (x < 0 || y < 0 || width <= 0 || height <= 0 ||
                width > parent.MaxS - parent.S - x || height > parent.MaxT - parent.T - y)
                throw new ArgumentOutOfRangeException(nameof(width), "The region must fit inside its parent.");
        }
    }
}
