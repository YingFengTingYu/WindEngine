namespace WindEngine.Graphics.Rendering
{
    /// <summary>Controls the pixel resolution used to render an application's entire frame.</summary>
    public readonly record struct FrameRenderResolution
    {
        private readonly double scale;
        private readonly int maxWidth;
        private readonly int maxHeight;

        private FrameRenderResolution(double scale, int maxWidth, int maxHeight)
        {
            this.scale = scale;
            this.maxWidth = maxWidth;
            this.maxHeight = maxHeight;
        }

        /// <summary>Renders directly at the drawable's native resolution.</summary>
        public static FrameRenderResolution Native => default;

        /// <summary>Renders at a fraction of the drawable size, from greater than zero through one.</summary>
        public static FrameRenderResolution AtScale(double scale)
        {
            if (!double.IsFinite(scale) || scale <= 0 || scale > 1)
                throw new ArgumentOutOfRangeException(nameof(scale));
            return scale == 1 ? Native : new(scale, 0, 0);
        }

        /// <summary>Fits the drawable inside a pixel limit while preserving its aspect ratio and never enlarging it.</summary>
        public static FrameRenderResolution FitWithin(int maxWidth, int maxHeight)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHeight);
            return new(0, maxWidth, maxHeight);
        }

        /// <summary>Returns the frame size in pixels for a given drawable size.</summary>
        public (int Width, int Height) GetSize(int drawableWidth, int drawableHeight)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(drawableWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(drawableHeight);
            double factor = this.scale == 0 ? 1 : this.scale;
            if (this.maxWidth != 0)
                factor = Math.Min(1, Math.Min((double)this.maxWidth / drawableWidth, (double)this.maxHeight / drawableHeight));

            return (Math.Max(1, (int)Math.Round(drawableWidth * factor)),
                Math.Max(1, (int)Math.Round(drawableHeight * factor)));
        }
    }
}
