using System;

namespace WindEngine.UI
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
