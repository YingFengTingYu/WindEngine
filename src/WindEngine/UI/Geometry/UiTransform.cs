using System;

namespace WindEngine.UI.Geometry
{
    public readonly record struct UiTransform(float OffsetX, float OffsetY, float ScaleX, float ScaleY)
    {
        public static UiTransform Identity { get; } = new(0f, 0f, 1f, 1f);

        public UiTransform Append(UiRect bounds, float scaleX, float scaleY, UiPoint scalePivot)
        {
            float pivotX = bounds.Width * scalePivot.X;
            float pivotY = bounds.Height * scalePivot.Y;
            float localOffsetX = bounds.X + (pivotX * (1f - scaleX));
            float localOffsetY = bounds.Y + (pivotY * (1f - scaleY));
            return new UiTransform(OffsetX + (localOffsetX * ScaleX), OffsetY + (localOffsetY * ScaleY), ScaleX * scaleX, ScaleY * scaleY);
        }

        public UiTransform Translate(UiPoint offset) =>
            new(OffsetX + offset.X * ScaleX, OffsetY + offset.Y * ScaleY, ScaleX, ScaleY);

        public UiPoint InversePoint(UiPoint point) =>
            InverseVector(new(point.X - OffsetX, point.Y - OffsetY));

        public UiPoint InverseVector(UiPoint delta) =>
            new(ScaleX == 0 ? 0 : delta.X / ScaleX, ScaleY == 0 ? 0 : delta.Y / ScaleY);

        public UiRect InverseRect(UiRect rect)
        {
            if (ScaleX == 0 || ScaleY == 0) return UiRect.Empty;
            var origin = InversePoint(new(rect.X, rect.Y));
            var size = InverseVector(new(rect.Width, rect.Height));
            return new(origin.X, origin.Y, size.X, size.Y);
        }

        public UiPoint TransformPoint(UiPoint point)
        {
            return new UiPoint(OffsetX + (point.X * ScaleX), OffsetY + (point.Y * ScaleY));
        }

        public UiRect TransformRect(UiRect rect)
        {
            UiPoint topLeft = TransformPoint(new UiPoint(rect.Left, rect.Top));
            UiPoint bottomRight = TransformPoint(new UiPoint(rect.Right, rect.Bottom));
            float left = Math.Min(topLeft.X, bottomRight.X);
            float top = Math.Min(topLeft.Y, bottomRight.Y);
            float right = Math.Max(topLeft.X, bottomRight.X);
            float bottom = Math.Max(topLeft.Y, bottomRight.Y);
            return new UiRect(left, top, right - left, bottom - top);
        }
    }
}
