using System.Runtime.CompilerServices;
using WindEngine.Graphics.Geometry;
using System;
using System.Collections.Generic;

namespace WindEngine.Graphics.Imaging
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

    /// <summary>Logical drawing size and a physical texel region. Only views borrow a parent.</summary>
    public abstract class Image : IDisposable
    {
        public int Flags { get; set; }
        public string FilePath { get; set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int NumRows { get; set; } = 1;
        public int NumCols { get; set; } = 1;
        public AnimInfo AnimInfo { get; set; }
        public float InvScale { get; private set; } = 1;
        public Point Offset { get; set; }

        private Image parentImage;
        private uint generation;
        private uint parentGeneration;
        public int S { get; }
        public int T { get; }
        public int PixelWidth { get; private set; }
        public int PixelHeight { get; private set; }
        public Rect Region => new(S, T, PixelWidth, PixelHeight);

        protected Image(int width, int height) => Reset(width, height);

        internal Image(Image parent, int s, int t, int width, int height)
        {
            ArgumentNullException.ThrowIfNull(parent);
            ObjectDisposedException.ThrowIf(parent.IsDisposed, parent);
            if (s < 0 || t < 0 || width <= 0 || height <= 0 ||
                width > parent.PixelWidth - s || height > parent.PixelHeight - t)
                throw new ArgumentOutOfRangeException(nameof(width), "The region must fit inside its parent.");
            ReplaceParent(parent);
            S = s;
            T = t;
            PixelWidth = width;
            PixelHeight = height;
            SetInvScale(parent.InvScale);
        }

        public virtual ImageDataLocation DataLocation => IsDisposed ? ImageDataLocation.None :
            parentImage?.DataLocation ?? ImageDataLocation.None;
        public virtual bool IsDisposed => parentImage != null &&
            (parentGeneration != parentImage.generation || parentImage.IsDisposed);
        public int TextureX => S + (parentImage?.TextureX ?? 0);
        public int TextureY => T + (parentImage?.TextureY ?? 0);
        public int TextureWidth => parentImage?.TextureWidth ?? PixelWidth;
        public int TextureHeight => parentImage?.TextureHeight ?? PixelHeight;
        public Image ParentImage => parentImage;
        internal void ReplaceParent(Image parent)
        {
            parentImage = parent;
            parentGeneration = parent.generation;
        }
        public bool InAtlas => parentImage != null;

        public Image GetRenderSource()
        {
            if (parentImage == null) return this;
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            return parentImage.GetRenderSource();
        }

        /// <summary>Compares backing storage independently of region and logical scale.</summary>
        public bool SharesStorageWith(Image other)
        {
            if (other == null || IsDisposed || other.IsDisposed) return false;
            var a = GetRenderSource();
            var b = other.GetRenderSource();
            return ReferenceEquals(a, b) || a is DeviceImage first && b is DeviceImage second &&
                ReferenceEquals(first.ResourceIdentity, second.ResourceIdentity);
        }

        public bool IsSameRegion(Image other) => SharesStorageWith(other) &&
            TextureX == other.TextureX && TextureY == other.TextureY &&
            PixelWidth == other.PixelWidth && PixelHeight == other.PixelHeight;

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

        private protected void Reset(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            generation++;
            NumRows = NumCols = 1;
            AnimInfo = null;
            PixelWidth = Width = width;
            PixelHeight = Height = height;
            InvScale = 1;
            Offset = default;
        }

        /// <summary>Changes logical units only. Texture transfers always use physical pixels.</summary>
        public virtual void SetInvScale(float invScale)
        {
            if (!float.IsFinite(invScale) || invScale <= 0 || PixelWidth / (double)invScale > int.MaxValue ||
                PixelHeight / (double)invScale > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(invScale));
            if (invScale > Math.Min(PixelWidth, PixelHeight))
                throw new ArgumentOutOfRangeException(nameof(invScale), "The logical size must be positive.");
            Width = (int)(PixelWidth / (double)invScale);
            Height = (int)(PixelHeight / (double)invScale);
            InvScale = invScale;
        }

        public abstract void Dispose();

        internal static void AdjustTriangleTextureCoordinates(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles)
        {
            Image renderSource = texture.GetRenderSource();
            int textureWidth = renderSource.TextureWidth;
            int textureHeight = renderSource.TextureHeight;
            if (textureWidth <= 0 || textureHeight <= 0)
            {
                return;
            }

            float sourceWidth = texture.Width * texture.InvScale;
            float sourceHeight = texture.Height * texture.InvScale;
            for (int i = 0; i < numTriangles; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    vertices[i][j].U = (vertices[i][j].U * sourceWidth + texture.TextureX) / textureWidth;
                    vertices[i][j].V = (vertices[i][j].V * sourceHeight + texture.TextureY) / textureHeight;
                }
            }
        }

        internal static void AdjustTextureCoordinates(Image texture, Span<TriVertex> vertices)
        {
            Image renderSource = texture.GetRenderSource();
            int textureWidth = renderSource.TextureWidth;
            int textureHeight = renderSource.TextureHeight;
            if (textureWidth <= 0 || textureHeight <= 0)
            {
                return;
            }

            float sourceWidth = texture.Width * texture.InvScale;
            float sourceHeight = texture.Height * texture.InvScale;
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i].U = (vertices[i].U * sourceWidth + texture.TextureX) / textureWidth;
                vertices[i].V = (vertices[i].V * sourceHeight + texture.TextureY) / textureHeight;
            }
        }
    }

}
