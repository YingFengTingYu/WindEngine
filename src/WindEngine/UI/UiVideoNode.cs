using System;

namespace WindEngine.UI
{
    public class UiVideoNode : UiNode, IDisposable
    {
        private IVideoPlayer player;
        private int naturalWidth = -1;
        private int naturalHeight = -1;
        public IVideoPlayer Player
        {
            get => this.player;
            set
            {
                if (this.player == value)
                {
                    return;
                }

                if (OwnsPlayer)
                {
                    this.player?.Dispose();
                }
                else
                {
                    this.player?.SetDisplayArea(VideoDisplayArea.Hidden);
                }

                this.player = value;
                this.naturalWidth = -1;
                this.naturalHeight = -1;
                InvalidateMeasure();
            }
        }

        public bool OwnsPlayer { get; set; } = true;
        public bool AutoPlay { get; set; } = true;

        public void Dispose()
        {
            if (OwnsPlayer)
            {
                this.player?.Dispose();
            }
            else
            {
                this.player?.SetDisplayArea(VideoDisplayArea.Hidden);
            }

            this.player = null;
            this.naturalWidth = -1;
            this.naturalHeight = -1;
            GC.SuppressFinalize(this);
        }

        public override void OnUnreachable()
        {
            base.OnUnreachable();
            Dispose();
        }

        protected override void DrawSelf(Graphics g)
        {
            if (this.player != null)
            {
                this.player.Update();
                if (this.naturalWidth != this.player.Width || this.naturalHeight != this.player.Height)
                {
                    this.naturalWidth = this.player.Width;
                    this.naturalHeight = this.player.Height;
                    InvalidateMeasure();
                }

                if (AutoPlay && this.player.State == VideoPlaybackState.Ready)
                {
                    this.player.Play();
                }

                if (this.player.State is VideoPlaybackState.Failed or VideoPlaybackState.Disposed)
                {
                    this.player.SetDisplayArea(VideoDisplayArea.Hidden);
                    return;
                }
                this.player.SetDisplayArea(GetDisplayArea());
                if (this.player.Frame is { Width: > 0, Height: > 0 } frame)
                {
                    float scale = Math.Min(Bounds.Width / frame.Width, Bounds.Height / frame.Height);
                    float width = frame.Width * scale, height = frame.Height * scale;
                    var local = new UiRect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
                    UiImageDrawing.DrawImage(g, frame, new Rect(0, 0, frame.Width, frame.Height),
                        GetAbsoluteTransform().TransformRect(local), Color.White);
                }
            }
        }

        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            bool stretchX = Layout.AnchorMin.X != Layout.AnchorMax.X || Layout.HorizontalAlignment == UiHorizontalAlignment.Stretch;
            bool stretchY = Layout.AnchorMin.Y != Layout.AnchorMax.Y || Layout.VerticalAlignment == UiVerticalAlignment.Stretch;
            float measuredWidth = Math.Max(0, this.player?.Width ?? 0);
            float measuredHeight = Math.Max(0, this.player?.Height ?? 0);
            float width = Layout.Width ?? (stretchX ? availableSize.Width : measuredWidth);
            float height = Layout.Height ?? (stretchY ? availableSize.Height : measuredHeight);
            return new UiSize(ClampSize(width, Layout.MinWidth, Layout.MaxWidth), ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
        }

        protected override void OnHiddenFromTree()
        {
            this.player?.SetDisplayArea(VideoDisplayArea.Hidden);
            base.OnHiddenFromTree();
        }

        private VideoDisplayArea GetDisplayArea()
        {
            UiRect bounds = GetAbsoluteBounds();
            ScreenScales scales = Services?.ScreenScales;
            double screenWidth = scales?.Width ?? Services?.Render.ScreenWidth ?? 0;
            double screenHeight = scales?.Height ?? Services?.Render.ScreenHeight ?? 0;
            if (screenWidth <= 0.0 || screenHeight <= 0.0 || bounds.Width <= 0f || bounds.Height <= 0f)
            {
                return VideoDisplayArea.Hidden;
            }

            double scaleX = scales?.ScaleRatioX ?? 1.0;
            double scaleY = scales?.ScaleRatioY ?? 1.0;
            double translationX = scales?.TranslationX ?? 0.0;
            double translationY = scales?.TranslationY ?? 0.0;
            double left = (bounds.X * scaleX + translationX) / screenWidth;
            double top = (bounds.Y * scaleY + translationY) / screenHeight;
            double right = ((bounds.X + bounds.Width) * scaleX + translationX) / screenWidth;
            double bottom = ((bounds.Y + bounds.Height) * scaleY + translationY) / screenHeight;
            left = Math.Clamp(left, 0.0, 1.0);
            top = Math.Clamp(top, 0.0, 1.0);
            right = Math.Clamp(right, left, 1.0);
            bottom = Math.Clamp(bottom, top, 1.0);
            return new VideoDisplayArea(left, top, right - left, bottom - top, right > left && bottom > top);
        }

        private static float ClampSize(float size, float? minimum, float? maximum)
        {
            float result = Math.Max(0f, size);
            if (minimum.HasValue)
            {
                result = Math.Max(result, minimum.Value);
            }

            if (maximum.HasValue)
            {
                result = Math.Min(result, maximum.Value);
            }

            return Math.Max(0f, result);
        }
    }
}
