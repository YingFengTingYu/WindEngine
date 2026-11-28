using System;

namespace WindEngine
{
    public class MemoryImageRenderData
    {
        public MemoryImage Image;
        public int BitsChangedCount;
        public bool Additive;
        public object NativeData;
        public bool Invalid;
        public MemoryImageRenderData(MemoryImage image, bool additive)
        {
            this.Image = image;
            this.Additive = additive;
            this.BitsChangedCount = image?.BitsChangedCount ?? 0;
            this.Invalid = false;
        }

        public bool IsStale => this.Invalid || this.Image == null || this.BitsChangedCount != this.Image.BitsChangedCount;

        public void MarkCurrent()
        {
            this.BitsChangedCount = this.Image?.BitsChangedCount ?? 0;
            this.Invalid = false;
        }

        public void Invalidate()
        {
            this.Invalid = true;
            this.NativeData = null;
        }
    }

    public /*internal*/ class MemoryImage : Image, IDisposable
    {
        private static uint nextId;
        public uint Id;
        public int[] Bits;
        public int BitsChangedCount;
        public int[] ColorTable;
        public byte[] ColorIndices;
        public int ForcedMode;
        public bool HasTrans;
        public bool HasAlpha;
        public bool IsVolatile;
        public bool ShouldPurgeBits;
        public bool WantPal;
        public byte[] NativeAlphaData;
        public byte[] RLAlphaData;
        public byte[] RLAdditiveData;
        public bool BitsChanged;
        public object App;
        public MemoryImageRenderData NormalRenderData;
        public MemoryImageRenderData AdditiveRenderData;
        public int ActualWidth;
        public int ActualHeight;
        public MemoryImage()
        {
            InitMemoryImageFields();
        }

        private void InitMemoryImageFields()
        {
            this.Id = 0U;
            this.Bits = null;
            this.BitsChangedCount = 0;
            this.ColorTable = null;
            this.ColorIndices = null;
            this.ForcedMode = 0;
            this.HasTrans = false;
            this.HasAlpha = false;
            this.IsVolatile = false;
            this.ShouldPurgeBits = false;
            this.WantPal = false;
            this.NativeAlphaData = null;
            this.RLAlphaData = null;
            this.RLAdditiveData = null;
            this.BitsChanged = false;
            this.App = null;
            this.NormalRenderData = null;
            this.AdditiveRenderData = null;
            this.ActualWidth = 0;
            this.ActualHeight = 0;
        }

        private int BitsWidth => this.ActualWidth > 0 ? this.ActualWidth : this.Width;
        private int BitsHeight => this.ActualHeight > 0 ? this.ActualHeight : this.Height;

        private static int ClampByte(int value)
        {
            if (value < 0)
            {
                return 0;
            }

            return value > 255 ? 255 : value;
        }

        private static int PackColor(Color color)
        {
            return unchecked((int)(((uint)ClampByte(color.Alpha) << 24) | ((uint)ClampByte(color.Red) << 16) | ((uint)ClampByte(color.Green) << 8) | (uint)ClampByte(color.Blue)));
        }

        private static int BlendNormal(int destination, Color source)
        {
            int sourceAlpha = ClampByte(source.Alpha);
            if (sourceAlpha <= 0)
            {
                return destination;
            }

            if (sourceAlpha >= 255)
            {
                return PackColor(source);
            }

            uint dest = unchecked((uint)destination);
            int inverseAlpha = 255 - sourceAlpha;
            int destAlpha = (int)(dest >> 24);
            int destRed = (int)((dest >> 16) & 0xFF);
            int destGreen = (int)((dest >> 8) & 0xFF);
            int destBlue = (int)(dest & 0xFF);
            int outAlpha = sourceAlpha + (destAlpha * inverseAlpha + 127) / 255;
            int outRed = (ClampByte(source.Red) * sourceAlpha + destRed * inverseAlpha + 127) / 255;
            int outGreen = (ClampByte(source.Green) * sourceAlpha + destGreen * inverseAlpha + 127) / 255;
            int outBlue = (ClampByte(source.Blue) * sourceAlpha + destBlue * inverseAlpha + 127) / 255;
            return unchecked((int)(((uint)ClampByte(outAlpha) << 24) | ((uint)outRed << 16) | ((uint)outGreen << 8) | (uint)outBlue));
        }

        private static int BlendAdditive(int destination, Color source)
        {
            int sourceAlpha = ClampByte(source.Alpha);
            if (sourceAlpha <= 0)
            {
                return destination;
            }

            uint dest = unchecked((uint)destination);
            int destAlpha = (int)(dest >> 24);
            int destRed = (int)((dest >> 16) & 0xFF);
            int destGreen = (int)((dest >> 8) & 0xFF);
            int destBlue = (int)(dest & 0xFF);
            int addRed = (ClampByte(source.Red) * sourceAlpha + 127) / 255;
            int addGreen = (ClampByte(source.Green) * sourceAlpha + 127) / 255;
            int addBlue = (ClampByte(source.Blue) * sourceAlpha + 127) / 255;
            int outAlpha = ClampByte(destAlpha + sourceAlpha);
            int outRed = ClampByte(destRed + addRed);
            int outGreen = ClampByte(destGreen + addGreen);
            int outBlue = ClampByte(destBlue + addBlue);
            return unchecked((int)(((uint)outAlpha << 24) | ((uint)outRed << 16) | ((uint)outGreen << 8) | (uint)outBlue));
        }

        private static int BlendSourceAlphaDestinationAlpha(int destination, Color source)
        {
            uint pixel = unchecked((uint)destination);
            int destAlpha = (int)(pixel >> 24);
            int sourceAlpha = ClampByte(source.Alpha);
            int Channel(int sourceChannel, int destinationChannel) =>
                ClampByte((ClampByte(sourceChannel) * sourceAlpha + destinationChannel * destAlpha + 127) / 255);

            int alpha = Channel(sourceAlpha, destAlpha);
            int red = Channel(source.Red, (int)((pixel >> 16) & 255));
            int green = Channel(source.Green, (int)((pixel >> 8) & 255));
            int blue = Channel(source.Blue, (int)(pixel & 255));
            return unchecked((int)((uint)alpha << 24 | (uint)red << 16 | (uint)green << 8 | (uint)blue));
        }

        private static int BlendPixel(int destination, Color source, int drawMode)
        {
            if (drawMode == (int)DrawMode.Additive)
            {
                return BlendAdditive(destination, source);
            }

            if (drawMode == (int)DrawMode.SourceAlphaDestinationAlpha)
            {
                return BlendSourceAlphaDestinationAlpha(destination, source);
            }

            return BlendNormal(destination, source);
        }

        private static Color WithAlpha(Color color, int alpha)
        {
            color.Alpha = ClampByte(alpha);
            return color;
        }

        private void UpdateAlphaFlags(Color color)
        {
            if (ClampByte(color.Alpha) < 255)
            {
                this.HasTrans = true;
                this.HasAlpha = true;
            }
        }

        private bool PutPixelUnchecked(int x, int y, Color color, int drawMode)
        {
            int bitsWidth = BitsWidth;
            this.Bits[y * bitsWidth + x] = BlendPixel(this.Bits[y * bitsWidth + x], color, drawMode);
            UpdateAlphaFlags(color);
            return true;
        }

        private bool PutPixel(int x, int y, Color color, int drawMode)
        {
            if (this.Bits == null || x < 0 || y < 0 || x >= BitsWidth || y >= BitsHeight)
            {
                return false;
            }

            return PutPixelUnchecked(x, y, color, drawMode);
        }

        private bool FillSpan(int x, int y, int width, Color color, int drawMode)
        {
            if (this.Bits == null || width <= 0 || y < 0 || y >= BitsHeight)
            {
                return false;
            }

            int startX = Math.Max(0, x);
            int endX = Math.Min(BitsWidth, x + width);
            if (startX >= endX)
            {
                return false;
            }

            int bitsWidth = BitsWidth;
            int start = y * bitsWidth + startX;
            if (drawMode is not ((int)DrawMode.Additive or (int)DrawMode.SourceAlphaDestinationAlpha) && ClampByte(color.Alpha) >= 255)
            {
                Array.Fill(this.Bits, PackColor(color), start, endX - startX);
            }
            else
            {
                for (int index = start; index < start + endX - startX; index++)
                {
                    this.Bits[index] = BlendPixel(this.Bits[index], color, drawMode);
                }
            }

            UpdateAlphaFlags(color);
            return true;
        }

        private double EffectiveInvScale => this.InvScale > 0f ? this.InvScale : 1.0;

        private Rect LogicalToActualRect(Rect rect)
        {
            double invScale = EffectiveInvScale;
            if (invScale == 1.0)
            {
                return rect;
            }

            int x1 = (int)Math.Floor(rect.X * invScale);
            int y1 = (int)Math.Floor(rect.Y * invScale);
            int x2 = (int)Math.Ceiling((rect.X + rect.Width) * invScale);
            int y2 = (int)Math.Ceiling((rect.Y + rect.Height) * invScale);
            return new Rect(x1, y1, x2 - x1, y2 - y1);
        }

        private double LogicalToActual(double value)
        {
            return value * EffectiveInvScale;
        }

        private int ActualToLogical(int value)
        {
            return (int)Math.Floor(value / EffectiveInvScale);
        }

        private static bool TryResolveMemorySource(Image image, out MemoryImage source, out int sourceS, out int sourceT)
        {
            source = null;
            sourceS = 0;
            sourceT = 0;
            Image current = image;
            int depth = 0;
            while (current != null && depth++ < 32)
            {
                if (current is MemoryImage memoryImage && memoryImage.Bits != null)
                {
                    source = memoryImage;
                    return true;
                }

                sourceS += current.S;
                sourceT += current.T;
                current = current.ParentImage;
            }

            return false;
        }

        private static Rect SourceRectToActual(Image image, Rect sourceRect, int sourceS, int sourceT)
        {
            double invScale = image.InvScale > 0f ? image.InvScale : 1.0;
            int x1 = sourceS + (int)Math.Floor(sourceRect.X * invScale);
            int y1 = sourceT + (int)Math.Floor(sourceRect.Y * invScale);
            int x2 = sourceS + (int)Math.Ceiling((sourceRect.X + sourceRect.Width) * invScale);
            int y2 = sourceT + (int)Math.Ceiling((sourceRect.Y + sourceRect.Height) * invScale);
            return new Rect(x1, y1, x2 - x1, y2 - y1);
        }

        private static Color ModulatePackedColor(int packedColor, Color color)
        {
            uint pixel = unchecked((uint)packedColor);
            int sourceAlpha = (int)(pixel >> 24);
            int tintAlpha = ClampByte(color.Alpha);
            if (sourceAlpha <= 0 || tintAlpha <= 0)
            {
                return Color.Transparent;
            }

            int sourceRed = (int)((pixel >> 16) & 0xFF);
            int sourceGreen = (int)((pixel >> 8) & 0xFF);
            int sourceBlue = (int)(pixel & 0xFF);
            return new Color((sourceRed * ClampByte(color.Red) + 127) / 255, (sourceGreen * ClampByte(color.Green) + 127) / 255, (sourceBlue * ClampByte(color.Blue) + 127) / 255, (sourceAlpha * tintAlpha + 127) / 255);
        }

        private bool BlitMemoryImage(Image sourceImage, Rect sourceRect, Rect destinationRect, Rect clipRect, Color color, int drawMode, bool mirror)
        {
            if (this.Bits == null || sourceImage == null || sourceRect.Width <= 0 || sourceRect.Height <= 0 || destinationRect.Width <= 0 || destinationRect.Height <= 0 || !TryResolveMemorySource(sourceImage, out MemoryImage sourceMemory, out int sourceS, out int sourceT))
            {
                return false;
            }

            Rect actualDestination = LogicalToActualRect(destinationRect);
            Rect actualClip = LogicalToActualRect(clipRect);
            Rect clippedDestination = actualDestination.Intersection(actualClip).Intersection(new Rect(0, 0, BitsWidth, BitsHeight));
            if (actualDestination.Width <= 0 || actualDestination.Height <= 0 || clippedDestination.Width <= 0 || clippedDestination.Height <= 0)
            {
                return false;
            }

            Rect actualSource = SourceRectToActual(sourceImage, sourceRect, sourceS, sourceT);
            if (actualSource.Width <= 0 || actualSource.Height <= 0)
            {
                return false;
            }

            Rect sourceBounds = new(0, 0, sourceMemory.BitsWidth, sourceMemory.BitsHeight);
            bool changed = false;
            int destRight = clippedDestination.X + clippedDestination.Width;
            int destBottom = clippedDestination.Y + clippedDestination.Height;
            for (int y = clippedDestination.Y; y < destBottom; y++)
            {
                double v = (y - actualDestination.Y) / (double)actualDestination.Height;
                int sourceY = actualSource.Y + Math.Min(actualSource.Height - 1, Math.Max(0, (int)(v * actualSource.Height)));
                if (sourceY < sourceBounds.Y || sourceY >= sourceBounds.Y + sourceBounds.Height)
                {
                    continue;
                }

                for (int x = clippedDestination.X; x < destRight; x++)
                {
                    double u = (x - actualDestination.X) / (double)actualDestination.Width;
                    int sourceOffsetX = Math.Min(actualSource.Width - 1, Math.Max(0, (int)(u * actualSource.Width)));
                    int sourceX = mirror ? actualSource.X + actualSource.Width - 1 - sourceOffsetX : actualSource.X + sourceOffsetX;
                    if (sourceX < sourceBounds.X || sourceX >= sourceBounds.X + sourceBounds.Width)
                    {
                        continue;
                    }

                    Color sourceColor = ModulatePackedColor(sourceMemory.Bits[sourceY * sourceMemory.BitsWidth + sourceX], color);
                    if (sourceColor.Alpha <= 0)
                    {
                        continue;
                    }

                    changed |= PutPixelUnchecked(x, y, sourceColor, drawMode);
                }
            }

            if (changed)
            {
                MarkBitsChanged();
            }

            return changed;
        }

        private void ReleaseBitsData()
        {
            this.Bits = null;
            this.ColorTable = null;
            this.ColorIndices = null;
            this.NativeAlphaData = null;
            this.RLAlphaData = null;
            this.RLAdditiveData = null;
        }

        private void ReleaseRenderData()
        {
            this.NormalRenderData?.Invalidate();
            this.AdditiveRenderData?.Invalidate();
            this.NormalRenderData = null;
            this.AdditiveRenderData = null;
        }

        protected virtual void InvalidateRenderData()
        {
            ReleaseRenderData();
        }

        protected virtual MemoryImageRenderData CreateRenderData(bool additive)
        {
            return new MemoryImageRenderData(this, additive);
        }

        public override ImageDataLocation DataLocation => (this.Bits != null ? ImageDataLocation.Cpu : ImageDataLocation.None) | base.DataLocation;
        public override int TextureWidth => ParentImage?.TextureWidth ?? (this.ActualWidth > 0 ? this.ActualWidth : base.TextureWidth);
        public override int TextureHeight => ParentImage?.TextureHeight ?? (this.ActualHeight > 0 ? this.ActualHeight : base.TextureHeight);

        public MemoryImageRenderData GetRenderData(bool additive)
        {
            if (additive)
            {
                if (this.AdditiveRenderData == null || this.AdditiveRenderData.IsStale)
                {
                    this.AdditiveRenderData = CreateRenderData(true);
                }

                return this.AdditiveRenderData;
            }

            if (this.NormalRenderData == null || this.NormalRenderData.IsStale)
            {
                this.NormalRenderData = CreateRenderData(false);
            }

            return this.NormalRenderData;
        }

        public void Clear()
        {
            Clear(new Color(0, 0, 0, 0));
        }

        public virtual void Clear(Color color)
        {
            if (this.Bits == null)
            {
                return;
            }

            Array.Fill(this.Bits, PackColor(color));
            bool hasAlpha = ClampByte(color.Alpha) < 255;
            this.HasTrans = hasAlpha;
            this.HasAlpha = hasAlpha;
            MarkBitsChanged();
        }

        public void Create(int width, int height)
        {
            ReleaseBitsData();
            ReleaseRenderData();
            this.Id = ++nextId;
            Reset(width, height);
            this.ActualWidth = width;
            this.ActualHeight = height;
            this.Bits = new int[Math.Max(0, width) * Math.Max(0, height)];
            this.BitsChangedCount = 0;
            this.BitsChanged = false;
            this.HasTrans = true;
            this.HasAlpha = this.HasTrans;
            this.ShouldPurgeBits = false;
            this.WantPal = false;
        }

        public void ClearBitsChanged()
        {
            this.BitsChanged = false;
        }

        public void PurgeBits()
        {
            if (!this.ShouldPurgeBits)
            {
                return;
            }

            ReleaseBitsData();
            ReleaseRenderData();
            ClearBitsChanged();
        }

        public override void SetInvScale(float invScale)
        {
            if (invScale <= 0f)
            {
                invScale = 1.0f;
            }

            if (this.ActualWidth > 0 || this.ActualHeight > 0)
            {
                int imageWidth = this.MaxS > this.S ? this.MaxS - this.S : this.ActualWidth;
                int imageHeight = this.MaxT > this.T ? this.MaxT - this.T : this.ActualHeight;
                this.Width = (int)(imageWidth / invScale);
                this.Height = (int)(imageHeight / invScale);
                this.InvScale = invScale;
                return;
            }

            base.SetInvScale(invScale);
        }

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
            if (this.Bits == null || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            Rect clipped = LogicalToActualRect(rect).Intersection(new Rect(0, 0, BitsWidth, BitsHeight));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return;
            }

            for (int y = clipped.Y; y < clipped.Y + clipped.Height; y++)
            {
                FillSpan(clipped.X, y, clipped.Width, color, drawMode);
            }

            MarkBitsChanged();
        }

        public override void ClearRect(Rect rect)
        {
            if (this.Bits == null || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            Rect clipped = LogicalToActualRect(rect).Intersection(new Rect(0, 0, BitsWidth, BitsHeight));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return;
            }

            int packedColor = PackColor(Color.Transparent);
            for (int y = clipped.Y; y < clipped.Y + clipped.Height; y++)
            {
                Array.Fill(this.Bits, packedColor, y * BitsWidth + clipped.X, clipped.Width);
            }

            this.HasTrans = true;
            this.HasAlpha = true;
            MarkBitsChanged();
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode)
        {
            if (this.Bits == null)
            {
                return;
            }

            int x0 = (int)Math.Round(LogicalToActual(startX));
            int y0 = (int)Math.Round(LogicalToActual(startY));
            int x1 = (int)Math.Round(LogicalToActual(endX));
            int y1 = (int)Math.Round(LogicalToActual(endY));
            int dx = Math.Abs(x1 - x0);
            int sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0);
            int sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            bool changed = false;
            while (true)
            {
                changed |= PutPixel(x0, y0, color, drawMode);
                if (x0 == x1 && y0 == y1)
                {
                    break;
                }

                int doubledError = error * 2;
                if (doubledError >= dy)
                {
                    error += dy;
                    x0 += sx;
                }

                if (doubledError <= dx)
                {
                    error += dx;
                    y0 += sy;
                }
            }

            if (changed)
            {
                MarkBitsChanged();
            }
        }

        public override void DrawLineAA(double startX, double startY, double endX, double endY, Color color, int drawMode)
        {
            DrawLine(startX, startY, endX, endY, color, drawMode);
        }

        public override void FillScanLines(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode)
        {
            int count = Math.Min(spanCount, spans.Length);
            bool changed = false;
            for (int i = 0; i < count; i++)
            {
                ImageSpan span = spans[i];
                Rect actualSpan = LogicalToActualRect(new Rect(span.X, span.Y, span.Width, 1));
                for (int y = actualSpan.Y; y < actualSpan.Y + actualSpan.Height; y++)
                {
                    changed |= FillSpan(actualSpan.X, y, actualSpan.Width, color, drawMode);
                }
            }

            if (changed)
            {
                MarkBitsChanged();
            }
        }

        public override void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int spanCount, Color color, int drawMode, ReadOnlySpan<byte> coverageInput, int coverXInput, int coverYInput, int coverWidth, int coverHeight)
        {
            if (this.Bits == null || coverWidth <= 0 || coverHeight <= 0 || coverageInput.IsEmpty)
            {
                return;
            }

            int count = Math.Min(spanCount, spans.Length);
            bool changed = false;
            for (int i = 0; i < count; i++)
            {
                ImageSpan span = spans[i];
                Rect actualSpan = LogicalToActualRect(new Rect(span.X, span.Y, span.Width, 1));
                int startX = Math.Max(0, actualSpan.X);
                int endX = Math.Min(BitsWidth, actualSpan.X + actualSpan.Width);
                int startY = Math.Max(0, actualSpan.Y);
                int endY = Math.Min(BitsHeight, actualSpan.Y + actualSpan.Height);
                if (startX >= endX || startY >= endY)
                {
                    continue;
                }

                for (int y = startY; y < endY; y++)
                {
                    int coverY = ActualToLogical(y) - coverYInput;
                    if (coverY < 0 || coverY >= coverHeight)
                    {
                        continue;
                    }

                    for (int x = startX; x < endX; x++)
                    {
                        int coverX = ActualToLogical(x) - coverXInput;
                        if (coverX < 0 || coverX >= coverWidth)
                        {
                            continue;
                        }

                        int coverageIndex = coverY * coverWidth + coverX;
                        if ((uint)coverageIndex >= (uint)coverageInput.Length)
                        {
                            continue;
                        }

                        int coverage = coverageInput[coverageIndex];
                        if (coverage == 0)
                        {
                            continue;
                        }

                        changed |= PutPixelUnchecked(x, y, WithAlpha(color, (ClampByte(color.Alpha) * coverage + 127) / 255), drawMode);
                    }
                }
            }

            if (changed)
            {
                MarkBitsChanged();
            }
        }

        public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            BlitMemoryImage(image, srcRect, new Rect(x, y, srcRect.Width, srcRect.Height), new Rect(0, 0, this.Width, this.Height), color, drawMode, false);
        }

        public override void StretchBlt(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
        {
            BlitMemoryImage(image, srcRect, destRect, clipRect, color, drawMode, false);
        }

        public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
        {
            BlitMemoryImage(image, srcRect, new Rect(x, y, srcRect.Width, srcRect.Height), new Rect(0, 0, this.Width, this.Height), color, drawMode, true);
        }

        public override void StretchBltMirror(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
        {
            BlitMemoryImage(image, srcRect, destRect, clipRect, color, drawMode, true);
        }

        public override void Dispose()
        {
            ReleaseBitsData();
            ReleaseRenderData();
            this.BitsChanged = false;
            this.BitsChangedCount = 0;
            this.HasTrans = false;
            this.HasAlpha = false;
            base.Dispose();
        }

        protected void MarkBitsChanged()
        {
            this.BitsChanged = true;
            this.BitsChangedCount++;
            InvalidateRenderData();
        }
    }
}
