using WindEngine.Video;
using WindEngine.Graphics.Drawing;
using System;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Controls
{
    public class UiVideoNode : UiNode, IDisposable
    {
        private VideoPlayer player;
        private int naturalWidth = -1;
        private int naturalHeight = -1;
        public VideoPlayer? Player
        {
            get => this.player;
            set
            {
                if (this.player == value)
                {
                    return;
                }

                var previous = this.player;
                this.player = value;
                this.naturalWidth = -1;
                this.naturalHeight = -1;
                InvalidateMeasure();
                if (OwnsPlayer) previous?.Dispose();
                else previous?.SetDisplayArea(VideoDisplayArea.Hidden);
            }
        }

        public bool OwnsPlayer { get; set; } = true;
        public bool AutoPlay { get; set; } = true;

        public void Dispose()
        {
            Player = null;
            GC.SuppressFinalize(this);
        }

        public override void OnUnreachable()
        {
            try { base.OnUnreachable(); }
            finally { Dispose(); }
        }

        internal override void UpdateTime(double now)
        {
            if (player == null) return;
            if (AutoPlay && player.State == VideoPlaybackState.Ready) player.Play();
            if (naturalWidth != player.Width || naturalHeight != player.Height)
            {
                naturalWidth = player.Width;
                naturalHeight = player.Height;
                InvalidateMeasure();
            }
        }

        protected override void DrawSelf(DrawingContext g)
        {
            if (this.player != null)
            {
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
            => Layout.MeasureControl(availableSize, new(Math.Max(0, player?.Width ?? 0), Math.Max(0, player?.Height ?? 0)));

        protected override void OnHiddenFromTree()
        {
            this.player?.SetDisplayArea(VideoDisplayArea.Hidden);
            base.OnHiddenFromTree();
        }

        private VideoDisplayArea GetDisplayArea()
        {
            UiRect bounds = GetAbsoluteBounds();
            double screenWidth = Services?.Viewport.PixelWidth ?? 0;
            double screenHeight = Services?.Viewport.PixelHeight ?? 0;
            if (screenWidth <= 0.0 || screenHeight <= 0.0 || bounds.Width <= 0f || bounds.Height <= 0f)
            {
                return VideoDisplayArea.Hidden;
            }

            var start = LocalToScreen(UiPoint.Zero);
            var end = LocalToScreen(new(Bounds.Width, Bounds.Height));
            double left = start.X / screenWidth;
            double top = start.Y / screenHeight;
            double right = end.X / screenWidth;
            double bottom = end.Y / screenHeight;
            left = Math.Clamp(left, 0.0, 1.0);
            top = Math.Clamp(top, 0.0, 1.0);
            right = Math.Clamp(right, left, 1.0);
            bottom = Math.Clamp(bottom, top, 1.0);
            return new VideoDisplayArea(left, top, right - left, bottom - top, right > left && bottom > top);
        }
    }
}
