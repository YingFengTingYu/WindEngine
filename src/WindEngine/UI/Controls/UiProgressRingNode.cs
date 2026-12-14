using WindEngine.Graphics.Drawing;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Controls
{
    /// <summary>A compact indicator for work with no known completion percentage.</summary>
    public sealed class UiProgressRingNode : UiNode
    {
        private const int SegmentCount = 32;
        private readonly Point[] segment = new Point[4];
        private double? startedAt;
        private int phase;
        private float thickness = 3f;
        private Color trackColor = new Color(22, 30, 40);
        private Color fillColor = new Color(92, 162, 208);

        public UiProgressRingNode()
        {
            Layout = new UiLayoutSpec();
            HitTestMode = UiHitTestMode.None;
        }

        public Color TrackColor { get => trackColor; set { trackColor = value; InvalidateVisual(); } }
        public Color FillColor { get => fillColor; set { fillColor = value; InvalidateVisual(); } }

        public float Thickness
        {
            get => thickness;
            set
            {
                if (!float.IsFinite(value) || value <= 0f)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                thickness = value;
                InvalidateVisual();
            }
        }

        public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
            new AccessibilityInfo(AccessibleName, AccessibilityRole.ProgressBar, Description: AccessibleDescription);

        internal override void UpdateTime(double now)
        {
            startedAt ??= now;
            int next = (int)(((now - startedAt.Value) % 1.2d) / 1.2d * SegmentCount);
            if (next != phase)
            {
                phase = next;
                InvalidateVisual();
            }
        }

        protected override UiSize MeasureSelf(UiSize availableSize) =>
            new UiSize(UiLayoutSpec.ClampSize(Layout.Width ?? Math.Min(24f, availableSize.Width), Layout.MinWidth, Layout.MaxWidth),
                UiLayoutSpec.ClampSize(Layout.Height ?? Math.Min(24f, availableSize.Height), Layout.MinHeight, Layout.MaxHeight));

        protected override void DrawSelf(DrawingContext g)
        {
            float radius = Math.Min(Bounds.Width, Bounds.Height) * 0.5f;
            if (radius <= 0f)
            {
                return;
            }

            float inner = Math.Max(0f, radius - Thickness);
            for (int i = 0; i < SegmentCount; i++)
            {
                float start = (i - SegmentCount / 4) * BclCompat.TauF / SegmentCount;
                float end = start + BclCompat.TauF / SegmentCount;
                segment[0] = At(start, radius);
                segment[1] = At(end, radius);
                segment[2] = At(end, inner);
                segment[3] = At(start, inner);
                int fromStart = (i - phase + SegmentCount) % SegmentCount;
                Color color = fromStart < SegmentCount / 4 ? FillColor : TrackColor;
                if (color.Alpha > 0)
                {
                    g.SetColor(color);
                    g.PolyFill(segment, segment.Length, true);
                }
            }
        }

        private Point At(float angle, float distance)
        {
            UiPoint point = LocalToAbsolute(new UiPoint(Bounds.Width * 0.5f + MathF.Cos(angle) * distance,
                Bounds.Height * 0.5f + MathF.Sin(angle) * distance));
            return new Point((int)MathF.Round(point.X), (int)MathF.Round(point.Y));
        }
    }
}
