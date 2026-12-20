#nullable enable annotations
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;

namespace WindEngine.Graphics.Imaging
{
    // A logical owner may supply pixels and replace its backing storage on the first write.
    // All regions are physical, relative to the backing image, including for nested views.
    internal interface IImagePixelSource
    {
        void Read(Rect region, Span<int> destination);
        void Write(Rect region, Array data);
    }

    /// <summary>Logical drawing size and a physical texel region. Only views borrow a parent.</summary>
    public abstract class Image : IDisposable
    {
        public int Flags { get; set; }
        public string? FilePath { get; set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int NumRows { get; set; } = 1;
        public int NumCols { get; set; } = 1;
        public AnimInfo? AnimInfo { get; set; }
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
            BclCompat.ThrowIfNull(parent);
            BclCompat.ThrowIfDisposed(parent.IsDisposed, parent);
            if (s < 0 || t < 0 || width <= 0 || height <= 0 ||
                width > parent.PixelWidth - s || height > parent.PixelHeight - t)
                throw new ArgumentOutOfRangeException(nameof(width), "The region must fit inside its parent.");
            ReplaceParent(parent);
            S = s;
            T = t;
            PixelWidth = width;
            PixelHeight = height;
            ApplyScale(parent.InvScale);
        }

        public virtual ImageDataLocation DataLocation => IsDisposed ? ImageDataLocation.None :
            parentImage?.DataLocation ?? ImageDataLocation.None;
        public virtual bool IsDisposed => parentImage != null &&
            (parentGeneration != parentImage.generation || parentImage.IsDisposed);
        public int TextureX => S + (parentImage?.TextureX ?? 0);
        public int TextureY => T + (parentImage?.TextureY ?? 0);
        public int TextureWidth => parentImage?.TextureWidth ?? PixelWidth;
        public int TextureHeight => parentImage?.TextureHeight ?? PixelHeight;
        public Image? ParentImage => parentImage;
        internal void ReplaceParent(Image parent)
        {
            parentImage = parent;
            parentGeneration = parent.generation;
        }
        public bool InAtlas => parentImage != null;

        internal AssetImage AssetOwner
        {
            get
            {
                for (var image = this; image != null; image = image.parentImage)
                    if (image is AssetImage asset) return asset;
                return null;
            }
        }

        /// <summary>Views share the residency policy of their whole atlas page.</summary>
        public TextureResidency Residency
        {
            get => AssetOwner?.Policy ?? TextureResidency.Pinned;
            set
            {
                BclCompat.ThrowIfDisposed(IsDisposed, this);
                if (AssetOwner is { } asset) asset.ChangePolicy(value);
                else if (value != TextureResidency.Pinned)
                    throw new InvalidOperationException("This image has no reload source.");
            }
        }

        /// <summary>Whether this image has a live device copy. Does not trigger an upload.</summary>
        public virtual bool IsResident => !IsDisposed && (parentImage?.IsResident ?? (DataLocation & ImageDataLocation.Gpu) != 0);

        /// <summary>Returns a borrowed backing image. Reacquire after a trim or frame boundary.</summary>
        public Image GetRenderSource()
        {
            if (parentImage == null) return this;
            BclCompat.ThrowIfDisposed(IsDisposed, this);
            var root = this;
            while (root.parentImage != null)
            {
                if (root is AssetImage asset) return asset.Acquire();
                root = root.parentImage;
            }
            return root;
        }

        internal Rect TextureRegion => new(TextureX, TextureY, PixelWidth, PixelHeight);
        internal virtual IImagePixelSource PixelSource => parentImage?.PixelSource;

        internal virtual object ResourceIdentity => this;

        /// <summary>Compares backing storage independently of region and logical scale.</summary>
        public bool SharesStorageWith(Image? other)
        {
            if (other == null || IsDisposed || other.IsDisposed) return false;
            return ReferenceEquals(GetRenderSource().ResourceIdentity, other.GetRenderSource().ResourceIdentity);
        }

        public bool IsSameRegion(Image? other) => SharesStorageWith(other) &&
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
            BclCompat.ThrowIfNegativeOrZero(width);
            BclCompat.ThrowIfNegativeOrZero(height);
            generation++;
            NumRows = NumCols = 1;
            AnimInfo = null;
            PixelWidth = Width = width;
            PixelHeight = Height = height;
            InvScale = 1;
            Offset = default;
        }

        /// <summary>Changes logical units only. Texture transfers always use physical pixels.</summary>
        public void SetInvScale(float invScale)
        {
            BclCompat.ThrowIfDisposed(IsDisposed, this);
            ApplyScale(invScale);
        }

        // Cooked assets can end on a fractional texel along the shorter axis.
        // Keep the original logical extent even when its scale is inexact as a float.
        internal void SetAssetSize(int width, int height)
        {
            InvScale = Math.Max(PixelWidth, PixelHeight) / (float)Math.Max(width, height);
            Width = width;
            Height = height;
        }

        private void ApplyScale(float invScale)
        {
            if (!float.IsFinite(invScale) || invScale <= 0 || PixelWidth / (double)invScale > int.MaxValue ||
                PixelHeight / (double)invScale > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(invScale));
            if (invScale > Math.Min(PixelWidth, PixelHeight))
                throw new ArgumentOutOfRangeException(nameof(invScale), "The logical size must be positive.");
            // A view has its own logical dimensions. Only the owner can constrain or synchronize a cached upload.
            if (parentImage == null) PrepareScaleChange(invScale);
            Width = (int)(PixelWidth / (double)invScale);
            Height = (int)(PixelHeight / (double)invScale);
            InvScale = invScale;
        }

        private protected virtual void PrepareScaleChange(float invScale) { }

        public abstract void Dispose();
    }
}
