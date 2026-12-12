namespace WindEngine.Platforms.MacCatalyst.Input
{
    using CoreGraphics;
    using UIKit;

    internal sealed class MacCatalystPointerCursor : UIPointerInteractionDelegate
    {
        private readonly UIView view;
        private UIPointerInteraction? interaction;
        private UIPointerStyle? style;
        public MacCatalystPointerCursor(UIView view)
        {
            this.view = view;
        }

        public void SetSystemCursor(WindEngine.Input.MouseCursorType cursorType)
        {
            UIPointerStyle? previousStyle = style;
            if (cursorType == WindEngine.Input.MouseCursorType.Text)
            {
                // UIKit 没有桌面式链接手形；文本使用系统竖线，其余保留系统默认样式。
                using UIFont? font = UIFont.PreferredBody;
                using UIPointerShape shape = UIPointerShape.CreateBeam(font?.LineHeight ?? UIFont.SystemFontSize, UIAxis.Vertical);
                style = UIPointerStyle.Create(shape, UIAxis.Neither);
                if (interaction == null)
                {
                    interaction = new UIPointerInteraction(this);
                    view.AddInteraction(interaction);
                }

                interaction.Invalidate();
            }
            else
            {
                RemoveInteraction();
                style = null;
            }

            previousStyle?.Dispose();
        }

        public void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY)
        {
            if (rgba == null || width <= 0 || height <= 0 || width > rgba.Length / 4 / height)
            {
                return;
            }

            using UIBezierPath path = CreateOutline(rgba, width, height, hotSpotX, hotSpotY, view.ContentScaleFactor);
            UIPointerStyle? previousStyle = style;
            if (path.Empty)
            {
                // 空轮廓保留系统默认指针，不隐藏系统指针或回退到软件贴图。
                RemoveInteraction();
                style = null;
            }
            else
            {
                using UIPointerShape shape = UIPointerShape.Create(path);
                style = UIPointerStyle.Create(shape, UIAxis.Neither);
                if (interaction == null)
                {
                    interaction = new UIPointerInteraction(this);
                    view.AddInteraction(interaction);
                }

                interaction.Invalidate();
            }

            previousStyle?.Dispose();
        }

        private static UIBezierPath CreateOutline(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY, nfloat scale)
        {
            // 只保留 alpha 边界，不能用逐行矩形代替轮廓，否则系统描边可能显示内部接缝。
            // 每条边沿顺时针方向绕实心像素，孔洞自然得到相反的绕向。
            Dictionary<(int X, int Y), List<(int X, int Y)>> edges = [];
            bool IsOpaque(int x, int y)
            {
                return x >= 0 && x < width && y >= 0 && y < height && rgba[(y * width + x) * 4 + 3] >= 128;
            }

            void AddEdge((int X, int Y) from, (int X, int Y) to)
            {
                if (!edges.TryGetValue(from, out List<(int X, int Y)>? destinations))
                {
                    destinations = [];
                    edges.Add(from, destinations);
                }

                destinations.Add(to);
            }

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!IsOpaque(x, y))
                    {
                        continue;
                    }

                    if (!IsOpaque(x, y - 1))
                    {
                        AddEdge((x, y), (x + 1, y));
                    }

                    if (!IsOpaque(x + 1, y))
                    {
                        AddEdge((x + 1, y), (x + 1, y + 1));
                    }

                    if (!IsOpaque(x, y + 1))
                    {
                        AddEdge((x + 1, y + 1), (x, y + 1));
                    }

                    if (!IsOpaque(x - 1, y))
                    {
                        AddEdge((x, y + 1), (x, y));
                    }
                }
            }

            UIBezierPath path = new();
            while (edges.Count > 0)
            {
                (int X, int Y) start = edges.First().Key;
                (int X, int Y) current = start;
                (int X, int Y) previous = start;
                path.MoveTo(new CGPoint((start.X - hotSpotX) / scale, (start.Y - hotSpotY) / scale));
                do
                {
                    List<(int X, int Y)> destinations = edges[current];
                    int index = 0;
                    if (destinations.Count > 1 && current != start)
                    {
                        // 对角相邻的像素在角点相遇时优先右转，保持各自的闭合边界。
                        (int X, int Y) first = destinations[0];
                        int cross = (current.X - previous.X) * (first.Y - current.Y) - (current.Y - previous.Y) * (first.X - current.X);
                        index = cross > 0 ? 0 : 1;
                    }

                    (int X, int Y) next = destinations[index];
                    destinations.RemoveAt(index);
                    if (destinations.Count == 0)
                    {
                        edges.Remove(current);
                    }

                    path.AddLineTo(new CGPoint((next.X - hotSpotX) / scale, (next.Y - hotSpotY) / scale));
                    previous = current;
                    current = next;
                }
                while (current != start);
                path.ClosePath();
            }

            return path;
        }

        public override UIPointerStyle? GetStyleForRegion(UIPointerInteraction interaction, UIPointerRegion region)
        {
            return style;
        }

        private void RemoveInteraction()
        {
            if (interaction != null)
            {
                view.RemoveInteraction(interaction);
                interaction.Dispose();
                interaction = null;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                RemoveInteraction();
                style?.Dispose();
                style = null;
            }

            base.Dispose(disposing);
        }
    }
}
