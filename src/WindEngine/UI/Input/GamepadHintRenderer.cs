using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System;
using System.Collections.Generic;
using WindEngine.Fonts;
using WindEngine.Text.Layout;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Input
{
    // 素材的单元格已经按逻辑键位排列，包括 Nintendo 与横握 Joy-Con。
    internal enum GamepadGlyph
    {
        Confirm = 0,
        Back = 1,
        Action = 2,
        Alternate = 3,
        RightStickUp = 14,
        RightStick = 16,
        RightStickDown = 18,
        LeftTrigger = 21,
        RightTrigger = 22,
        LeftShoulder = 23,
        RightShoulder = 24,
        View = 25,
        Menu = 26,
        DPad = 28,
        LeftStick = 29
    }

    internal readonly record struct GamepadHintSource(InputGamePadType Type, bool Keyboard = false);
    internal readonly record struct GamepadHint(GamepadGlyph Glyph, string TextKey = null, GamepadGlyph? SecondGlyph = null, GamepadHintSource? FirstSource = null, GamepadHintSource? SecondSource = null);
    internal enum GamepadHintPlacement
    {
        Auto,
        Top,
        Bottom,
        Left,
        Right
    }

    internal sealed partial class GamepadHintRenderer
    {
        internal const int IconSize = 26;
        private readonly UiServices services;
        private readonly TextRunCache hintText = new(), keycap = new();
        internal GamepadHintRenderer(UiServices services) => this.services = services;
        internal Image GetButtons(InputGamePadType type) => this.services.GamepadButtons(type);
        internal void DrawGlyph(DrawingContext g, InputGamePadType type, GamepadGlyph glyph, int x, int y, int size = IconSize, bool keyboard = false)
        {
            if (keyboard)
            {
                DrawKeyboardGlyph(g, glyph, x, y, size);
                return;
            }

            Image image = GetButtons(type);
            if (image == null)
            {
                return;
            }

            int cell = (int)glyph;
            int width = image.Width / 6;
            int height = image.Height / 5;
            g.DrawImage(image, new Rect(x, y, size, size), new Rect(cell % 6 * width, cell / 6 * height, width, height));
        }

        private int GetWidth(GamepadHint hint, Font font, int iconSize = IconSize, bool keyboard = false)
        {
            return GetHintGlyphsWidth(hint, this.services.HintFont, iconSize, keyboard) + (hint.TextKey == null ? 0 : 4 + (int)Math.Ceiling(hintText.Get(font, this.services.Localization.Translate(hint.TextKey)).Width));
        }

        internal int GetHintGlyphsWidth(GamepadHint hint, Font keyFont, int iconSize = IconSize, bool keyboard = false)
        {
            return SourceWidth(hint.FirstSource?.Keyboard ?? keyboard) + (hint.SecondSource is GamepadHintSource second ? 6 + SourceWidth(second.Keyboard) : 0);
            int SourceWidth(bool isKeyboard) => GetGlyphWidth(hint.Glyph, keyFont, iconSize, isKeyboard) + (hint.SecondGlyph.HasValue ? GetGlyphWidth(hint.SecondGlyph.Value, keyFont, iconSize, isKeyboard) : 0);
        }

        internal void DrawHint(DrawingContext g, InputGamePadType type, GamepadHint hint, int x, int y, Font font, int iconSize = IconSize, bool keyboard = false)
        {
            DrawSource(hint.FirstSource ?? new(type, keyboard));
            if (hint.SecondSource is GamepadHintSource second)
            {
                x += 6;
                DrawSource(second);
            }

            if (hint.TextKey == null || font == null)
            {
                return;
            }

            string text = this.services.Localization.Translate(hint.TextKey);
            var run = hintText.Get(font, text);
            float baseline = y + (iconSize - font.LayoutHeight) / 2 + font.LayoutAscent;
            g.SetFont(font);
            g.SetColor(Color.Black);
            g.DrawPreparedRun(run, x + 5, baseline + 1, 1, 1);
            g.SetColor(Color.White);
            g.DrawPreparedRun(run, x + 4, baseline, 1, 1);
            void DrawSource(GamepadHintSource source)
            {
                DrawGlyph(g, source.Type, hint.Glyph, x, y, iconSize, source.Keyboard);
                x += GetGlyphWidth(hint.Glyph, this.services.HintFont, iconSize, source.Keyboard);
                if (hint.SecondGlyph is GamepadGlyph other)
                {
                    DrawGlyph(g, source.Type, other, x, y, iconSize, source.Keyboard);
                    x += GetGlyphWidth(other, this.services.HintFont, iconSize, source.Keyboard);
                }
            }
        }

        // 从底部向上预留行数，按实际文字宽度换行，并避开金币栏、关卡说明和按钮。
        internal void DrawStrip(DrawingContext g, InputGamePadType type, IReadOnlyList<GamepadHint> hints, Rect area, bool keyboard = false, IReadOnlyList<Rect> occupied = null)
        {
            Font font = this.services.HintFont;
            if (font == null || hints.Count == 0)
            {
                return;
            }

            List<(GamepadHint Hint, int X, int Row)> layout = new();
            int rows = 1;
            int top;
            while (true)
            {
                top = area.Y + area.Height - rows * 28;
                layout.Clear();
                int x = 0;
                int row = 0;
                foreach (GamepadHint hint in hints)
                {
                    int width = GetWidth(hint, font, keyboard: keyboard);
                    while (row < rows)
                    {
                        if (x > 0 && x + width > area.Width)
                        {
                            x = 0;
                            row++;
                            continue;
                        }

                        Rect bounds = new(area.X + x, top + row * 28, width, IconSize);
                        int nextX = x;
                        if (occupied != null)
                        {
                            foreach (Rect obstacle in occupied)
                            {
                                if (bounds.Intersects(obstacle))
                                {
                                    nextX = Math.Max(nextX, obstacle.X + obstacle.Width - area.X);
                                }
                            }
                        }

                        if (nextX != x)
                        {
                            x = nextX;
                            continue;
                        }

                        layout.Add((hint, x, row));
                        x += width + 14;
                        break;
                    }

                    if (row == rows)
                    {
                        break;
                    }
                }

                if (layout.Count == hints.Count)
                {
                    break;
                }

                rows++;
            }

            using var overlayScope = g.Borrow();
            DrawingContext overlay = overlayScope.Graphics;
            overlay.SetColorizeImages(false);
            foreach ((GamepadHint hint, int offset, int line) in layout)
            {
                DrawHint(overlay, type, hint, area.X + offset, top + line * 28, font, keyboard: keyboard);
            }
        }

        internal bool IsAvailable(UiNode node, UiNode scope)
        {
            for (UiNode current = node; current != null; current = current.Parent)
            {
                if (!current.Visible || !current.Enabled || current.GamepadHintsEnabled?.Invoke() == false)
                {
                    return false;
                }

                if (current == scope)
                {
                    return true;
                }
            }

            return false;
        }

        internal void DrawUi(DrawingContext g, UiNode scope, UiInputRouter router, UiRect viewport, InputGamePadType type, bool keyboard = false)
        {
            if (!IsAvailable(scope, scope))
            {
                return;
            }

            using var overlayScope = g.Borrow();
            DrawingContext overlay = overlayScope.Graphics;
            overlay.SetColorizeImages(false);
            List<UiRect> occupied = new();
            CollectButtons(scope);
            DrawShortcuts(scope);
            UiNode focused = router.FocusedNode;
            if (focused != null && IsAvailable(focused, scope) && focused.GetGamepadShortcut() == null && focused is not UiScrollViewNode && focused.GamepadShowFocusHint)
            {
                DrawAt(focused, new GamepadHint(focused is UiSliderNode ? GamepadGlyph.DPad : GamepadGlyph.Confirm));
            }

            void CollectButtons(UiNode node)
            {
                // 禁用按钮和复合卡片网格仍然可见，也要为它们保留空间。
                if (!node.Visible)
                {
                    return;
                }

                UiRect bounds = GetVisibleBounds(node, viewport);
                if (node.Focusable && (bounds.Width < viewport.Width * 0.7f || bounds.Height < 160))
                {
                    occupied.Add(bounds);
                }

                foreach (UiNode child in node.Children)
                {
                    CollectButtons(child);
                }
            }

            void DrawShortcuts(UiNode node)
            {
                if (!IsAvailable(node, scope))
                {
                    return;
                }

                if (node.GetGamepadShortcut() is GamepadHint hint)
                {
                    if (node == router.FocusedNode && node.GamepadShowFocusHint && hint.SecondGlyph == null && hint.Glyph != GamepadGlyph.Confirm)
                    {
                        hint = hint with
                        {
                            SecondGlyph = GamepadGlyph.Confirm
                        };
                    }

                    DrawAt(node, hint);
                }

                foreach (UiNode child in node.Children)
                {
                    DrawShortcuts(child);
                }
            }

            void DrawAt(UiNode node, GamepadHint hint)
            {
                UiRect bounds = GetVisibleBounds(node, viewport);
                if (bounds == UiRect.Empty)
                {
                    return;
                }

                int iconSize = node.GamepadHintIconSize;
                int width = GetWidth(hint, this.services.HintFont, iconSize, keyboard);
                UiRect placement = PlaceBeside(bounds, viewport, width, occupied, iconSize, node.GamepadHintPlacement);
                if (placement == UiRect.Empty)
                {
                    return;
                }

                occupied.Add(placement);
                DrawHint(overlay, type, hint, (int)placement.X, (int)placement.Y, this.services.HintFont, iconSize, keyboard);
            }
        }

        internal UiRect GetVisibleBounds(UiNode node, UiRect viewport)
        {
            UiRect bounds = node.GamepadHintBounds?.Invoke() ?? node.GetAbsoluteBounds();
            UiRect clip = viewport;
            for (UiNode parent = node.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is UiScrollViewNode)
                {
                    UiRect scroll = parent.GetAbsoluteBounds();
                    float left = Math.Max(clip.Left, scroll.Left);
                    float top = Math.Max(clip.Top, scroll.Top);
                    clip = new UiRect(left, top, Math.Max(0, Math.Min(clip.Right, scroll.Right) - left), Math.Max(0, Math.Min(clip.Bottom, scroll.Bottom) - top));
                }
            }

            if (bounds.Right <= clip.Left || bounds.Left >= clip.Right || bounds.Bottom <= clip.Top || bounds.Top >= clip.Bottom)
            {
                return UiRect.Empty;
            }

            float visibleLeft = Math.Max(bounds.Left, clip.Left);
            float visibleTop = Math.Max(bounds.Top, clip.Top);
            return new UiRect(visibleLeft, visibleTop, Math.Min(bounds.Right, clip.Right) - visibleLeft, Math.Min(bounds.Bottom, clip.Bottom) - visibleTop);
        }

        internal UiRect PlaceBeside(UiRect target, UiRect viewport, int width, IReadOnlyList<UiRect> occupied, int iconSize = IconSize, GamepadHintPlacement placement = GamepadHintPlacement.Auto)
        {
            UiRect left = new(target.Left - width - 4, target.Center.Y - iconSize / 2, width, iconSize);
            UiRect right = new(target.Right + 4, target.Center.Y - iconSize / 2, width, iconSize);
            UiRect top = new(target.Center.X - width / 2, target.Top - iconSize - 3, width, iconSize);
            UiRect bottom = new(target.Center.X - width / 2, target.Bottom + 3, width, iconSize);
            UiRect[] candidates = placement switch
            {
                GamepadHintPlacement.Top => [top],
                GamepadHintPlacement.Bottom => [bottom],
                GamepadHintPlacement.Left => [left],
                GamepadHintPlacement.Right => [right],
                _ => [left, right, top, bottom]
            };
            foreach (UiRect candidate in candidates)
            {
                if (candidate.Left < viewport.Left || candidate.Top < viewport.Top || candidate.Right > viewport.Right || candidate.Bottom > viewport.Bottom)
                {
                    continue;
                }

                bool overlaps = false;
                foreach (UiRect other in occupied)
                {
                    overlaps |= candidate.Left < other.Right && candidate.Right > other.Left && candidate.Top < other.Bottom && candidate.Bottom > other.Top;
                }

                if (!overlaps)
                {
                    return candidate;
                }
            }

            return UiRect.Empty;
        }
    }
}
