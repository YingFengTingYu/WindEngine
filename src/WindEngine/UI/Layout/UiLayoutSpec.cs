using System;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Layout
{
    public sealed class UiLayoutSpec
    {
        // Specs may be kept as templates by a screen long after its nodes were released.
        private WeakReference<UiNode> owner;
        private List<WeakReference<UiNode>> shared;

        internal void Attach(UiNode node)
        {
            if (owner == null) owner = new(node);
            else if (!owner.TryGetTarget(out _)) owner.SetTarget(node);
            else (shared ??= []).Add(new(node));
        }

        internal void Detach(UiNode node)
        {
            if (owner.TryGetTarget(out var first) && first == node) owner.SetTarget(null);
            else if (shared != null)
            {
                for (int i = shared.Count - 1; i >= 0; i--)
                    if (!shared[i].TryGetTarget(out var target) || target == node) shared.RemoveAt(i);
            }
        }

        private void Change<T>(ref T field, T value, bool measure = true)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            if (owner == null) return;
            if (owner.TryGetTarget(out var first)) Notify(first);
            if (shared == null) return;
            for (int i = shared.Count - 1; i >= 0; i--)
            {
                if (shared[i].TryGetTarget(out var target)) Notify(target);
                else shared.RemoveAt(i);
            }

            void Notify(UiNode node)
            {
                if (measure) node.InvalidateMeasure();
                else node.InvalidateArrange();
            }
        }

        public UiPoint AnchorMin { get; set => Change(ref field, value); }
        public UiPoint AnchorMax { get; set => Change(ref field, value); }
        public UiThickness Margin { get; set => Change(ref field, value); }
        public UiPoint Offset { get; set => Change(ref field, value, measure: false); }
        public float? Width { get; set => Change(ref field, value); }
        public float? Height { get; set => Change(ref field, value); }
        public float? MinWidth { get; set => Change(ref field, value); }
        public float? MinHeight { get; set => Change(ref field, value); }
        public float? MaxWidth { get; set => Change(ref field, value); }
        public float? MaxHeight { get; set => Change(ref field, value); }
        public UiHorizontalAlignment HorizontalAlignment { get; set => Change(ref field, value); }
        public UiVerticalAlignment VerticalAlignment { get; set => Change(ref field, value); }

        internal bool StretchesWidth => HorizontalAlignment == UiHorizontalAlignment.Stretch || AnchorMin.X != AnchorMax.X;
        internal bool StretchesHeight => VerticalAlignment == UiVerticalAlignment.Stretch || AnchorMin.Y != AnchorMax.Y;

        public static UiLayoutSpec Fill()
        {
            return Stretch(0f, 0f, 0f, 0f);
        }

        public static UiLayoutSpec Stretch(float left, float top, float right, float bottom)
        {
            return new UiLayoutSpec
            {
                AnchorMin = UiPoint.Zero,
                AnchorMax = new UiPoint(1f, 1f),
                Margin = new UiThickness(left, top, right, bottom),
                HorizontalAlignment = UiHorizontalAlignment.Stretch,
                VerticalAlignment = UiVerticalAlignment.Stretch
            };
        }

        public static UiLayoutSpec Absolute(float x, float y, float width, float height)
        {
            return new UiLayoutSpec
            {
                Offset = new UiPoint(x, y),
                Width = width,
                Height = height
            };
        }

        public static UiLayoutSpec Size(float width, float height)
        {
            return new UiLayoutSpec
            {
                Width = width,
                Height = height
            };
        }

        public static UiLayoutSpec Center(float width, float height)
        {
            return Anchored(0.5f, 0.5f, width, height, UiHorizontalAlignment.Center, UiVerticalAlignment.Center);
        }

        public static UiLayoutSpec Top(float left, float top, float right, float height)
        {
            return new UiLayoutSpec
            {
                AnchorMin = UiPoint.Zero,
                AnchorMax = new UiPoint(1f, 0f),
                Margin = new UiThickness(left, top, right, 0f),
                Height = height,
                HorizontalAlignment = UiHorizontalAlignment.Stretch
            };
        }

        public static UiLayoutSpec Bottom(float left, float bottom, float right, float height)
        {
            return new UiLayoutSpec
            {
                AnchorMin = new UiPoint(0f, 1f),
                AnchorMax = new UiPoint(1f, 1f),
                Margin = new UiThickness(left, 0f, right, 0f),
                Offset = new UiPoint(0f, -bottom),
                Height = height,
                HorizontalAlignment = UiHorizontalAlignment.Stretch,
                VerticalAlignment = UiVerticalAlignment.Bottom
            };
        }

        public static UiLayoutSpec TopRight(float right, float top, float width, float height)
        {
            return Anchored(1f, 0f, width, height, UiHorizontalAlignment.Right, UiVerticalAlignment.Top).WithOffset(-right, top);
        }

        public static UiLayoutSpec BottomRight(float right, float bottom, float width, float height)
        {
            return Anchored(1f, 1f, width, height, UiHorizontalAlignment.Right, UiVerticalAlignment.Bottom).WithOffset(-right, -bottom);
        }

        public static UiLayoutSpec Anchored(float anchorX, float anchorY, float width, float height, UiHorizontalAlignment horizontalAlignment, UiVerticalAlignment verticalAlignment)
        {
            UiPoint anchor = new(anchorX, anchorY);
            return new UiLayoutSpec
            {
                AnchorMin = anchor,
                AnchorMax = anchor,
                Width = width,
                Height = height,
                HorizontalAlignment = horizontalAlignment,
                VerticalAlignment = verticalAlignment
            };
        }

        public UiLayoutSpec WithMargin(float uniform)
        {
            return WithMargin(new UiThickness(uniform));
        }

        public UiLayoutSpec WithMargin(float left, float top, float right, float bottom)
        {
            return WithMargin(new UiThickness(left, top, right, bottom));
        }

        public UiLayoutSpec WithMargin(UiThickness margin)
        {
            Margin = margin;
            return this;
        }

        public UiLayoutSpec WithOffset(float x, float y)
        {
            Offset = new UiPoint(x, y);
            return this;
        }

        public UiLayoutSpec WithMinSize(float width, float height)
        {
            MinWidth = width;
            MinHeight = height;
            return this;
        }

        public UiLayoutSpec WithMaxSize(float width, float height)
        {
            MaxWidth = width;
            MaxHeight = height;
            return this;
        }

        public UiLayoutSpec WithAlignment(UiHorizontalAlignment horizontalAlignment, UiVerticalAlignment verticalAlignment)
        {
            HorizontalAlignment = horizontalAlignment;
            VerticalAlignment = verticalAlignment;
            return this;
        }

        public UiRect Arrange(UiRect parentBounds, UiSize desiredSize)
        {
            UiRect anchorRect = GetAnchorRect(parentBounds);
            float width = ResolveWidth(anchorRect, desiredSize);
            float height = ResolveHeight(anchorRect, desiredSize);
            float x = ResolveX(anchorRect, width);
            float y = ResolveY(anchorRect, height);
            return new UiRect(x, y, Math.Max(0f, width), Math.Max(0f, height));
        }

        // Intrinsic controls use the supplied slot on stretched axes. Containers resolve
        // anchor rectangles separately before measuring their children.
        internal UiSize MeasureControl(UiSize available, UiSize natural) =>
            new(ClampSize(Width ?? (StretchesWidth ? available.Width : natural.Width), MinWidth, MaxWidth),
                ClampSize(Height ?? (StretchesHeight ? available.Height : natural.Height), MinHeight, MaxHeight));

        internal UiSize ResolveMeasureSize(UiSize availableSize)
        {
            UiRect anchors = GetAnchorRect(new(0f, 0f, availableSize.Width, availableSize.Height));
            float width = ResolveWidth(anchors, availableSize);
            float height = ResolveHeight(anchors, availableSize);
            // Unbounded measure constraints have no finite anchor coordinates.
            return new(float.IsNaN(width) ? ClampSize(availableSize.Width, MinWidth, MaxWidth) : width,
                float.IsNaN(height) ? ClampSize(availableSize.Height, MinHeight, MaxHeight) : height);
        }

        private UiRect GetAnchorRect(UiRect parentBounds)
        {
            bool fillWidth = !Width.HasValue && HorizontalAlignment == UiHorizontalAlignment.Stretch && AnchorMin.X == AnchorMax.X;
            bool fillHeight = !Height.HasValue && VerticalAlignment == UiVerticalAlignment.Stretch && AnchorMin.Y == AnchorMax.Y;
            float left = (fillWidth ? parentBounds.Left : parentBounds.X + parentBounds.Width * AnchorMin.X) + Margin.Left;
            float top = (fillHeight ? parentBounds.Top : parentBounds.Y + parentBounds.Height * AnchorMin.Y) + Margin.Top;
            float right = (fillWidth ? parentBounds.Right : parentBounds.X + parentBounds.Width * AnchorMax.X) - Margin.Right;
            float bottom = (fillHeight ? parentBounds.Bottom : parentBounds.Y + parentBounds.Height * AnchorMax.Y) - Margin.Bottom;
            return new UiRect(left, top, Math.Max(0f, right - left), Math.Max(0f, bottom - top));
        }

        private float ResolveWidth(UiRect anchorRect, UiSize desiredSize)
        {
            float width;
            if (Width.HasValue)
            {
                width = Width.Value;
            }
            else if (StretchesWidth)
            {
                width = anchorRect.Width;
            }
            else
            {
                width = desiredSize.Width;
            }

            return ClampSize(width, MinWidth, MaxWidth);
        }

        private float ResolveHeight(UiRect anchorRect, UiSize desiredSize)
        {
            float height;
            if (Height.HasValue)
            {
                height = Height.Value;
            }
            else if (StretchesHeight)
            {
                height = anchorRect.Height;
            }
            else
            {
                height = desiredSize.Height;
            }

            return ClampSize(height, MinHeight, MaxHeight);
        }

        private float ResolveX(UiRect anchorRect, float width)
        {
            float x = HorizontalAlignment switch
            {
                UiHorizontalAlignment.Center => anchorRect.X + ((anchorRect.Width - width) * 0.5f),
                UiHorizontalAlignment.Right => anchorRect.Right - width,
                _ => anchorRect.X
            };
            return x + Offset.X;
        }

        private float ResolveY(UiRect anchorRect, float height)
        {
            float y = VerticalAlignment switch
            {
                UiVerticalAlignment.Center => anchorRect.Y + ((anchorRect.Height - height) * 0.5f),
                UiVerticalAlignment.Bottom => anchorRect.Bottom - height,
                _ => anchorRect.Y
            };
            return y + Offset.Y;
        }

        internal static float ClampSize(float size, float? minimum, float? maximum)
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
