namespace WindEngine.Platforms.macOS
{
    using AppKit;
    using CoreGraphics;
    using CGPoint = CoreGraphics.CGPoint;
    using Foundation;
    using WindEngine;
    using System;
    using System.Collections.Generic;

    public sealed class MacOSGameView : NSView, INSTextInputClient
    {
        private readonly MacOSTextInputHandler textInput;
        private readonly MacOSInputSource inputSource;
        private readonly MacOSDirectTouchRecognizer directTouchRecognizer;
        private NSObject? localKeyboardMonitor;
        private readonly Dictionary<(byte[] Rgba, int Width, int Height, int HotSpotX, int HotSpotY, nfloat Scale), NSCursor> cursorCache = [];
        private NSCursor? customCursor;
        private string markedText = string.Empty;
        private readonly HashSet<ushort> imeConsumedKeys = [];
        private bool interpretingKeyEvent;
        private bool compositionHandledKeyEvent;
        public MacOSGameView(CGRect frame, MacOSInputSource inputSource, MacOSTextInputHandler textInput) : base(frame)
        {
            this.textInput = textInput;
            this.inputSource = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
            directTouchRecognizer = new MacOSDirectTouchRecognizer(this, inputSource);
            AddGestureRecognizer(directTouchRecognizer);
            WantsLayer = true;
            UpdateLayerScale();
            PostsFrameChangedNotifications = true;
            localKeyboardMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown | NSEventMask.KeyUp | NSEventMask.FlagsChanged, HandleLocalKeyboardEvent);
        }

        internal Func<CGSize>? DrawableSizeProvider { get; set; }

        internal event Action<CGSize>? DrawableSizeChanged;
        internal Action? CursorRefreshRequested { get; set; }

        internal CGSize DrawableSize
        {
            get
            {
                if (DrawableSizeProvider != null)
                {
                    return DrawableSizeProvider();
                }

                nfloat scale = GetBackingScaleFactor();
                return new CGSize(Math.Max(1, Bounds.Width * scale), Math.Max(1, Bounds.Height * scale));
            }
        }

        public override bool AcceptsFirstResponder()
        {
            return true;
        }

        [Export("hasMarkedText")]
        public bool HasMarkedText => markedText.Length > 0;

        [Export("markedRange")]
        public NSRange MarkedRange => new(0, markedText.Length);

        [Export("selectedRange")]
        public NSRange SelectedRange => new(NSRange.NotFound, 0);

        [Export("validAttributesForMarkedText")]
        public NSString[] ValidAttributesForMarkedText => Array.Empty<NSString>();

        public override NSView? HitTest(CoreGraphics.CGPoint point)
        {
            return Bounds.Contains(point) ? this : null;
        }

        public override void ViewDidMoveToWindow()
        {
            base.ViewDidMoveToWindow();
            UpdateLayerScale();
            EnsureFirstResponder();
            DrawableSizeChanged?.Invoke(DrawableSize);
        }

        public override void SetFrameSize(CGSize newSize)
        {
            base.SetFrameSize(newSize);
            DrawableSizeChanged?.Invoke(DrawableSize);
        }

        internal void SetSystemCursor(MouseCursorType cursorType)
        {
            customCursor = cursorType switch
            {
                MouseCursorType.Link => NSCursor.PointingHandCursor,
                MouseCursorType.Text => NSCursor.IBeamCursor,
                _ => NSCursor.ArrowCursor
            };
            DiscardCursorRects();
            ResetCursorRects();
        }

        internal void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY)
        {
            if (rgba == null || width <= 0 || height <= 0 || rgba.Length < checked(width * height * 4))
            {
                return;
            }

            nfloat scale = GetBackingScaleFactor();
            (byte[] Rgba, int Width, int Height, int HotSpotX, int HotSpotY, nfloat Scale) key = (rgba, width, height, hotSpotX, hotSpotY, scale);
            if (!cursorCache.TryGetValue(key, out NSCursor? cursor))
            {
                using CGColorSpace colorSpace = CGColorSpace.CreateDeviceRGB();
                using CGBitmapContext context = new(rgba, width, height, 8, checked(width * 4), colorSpace, CGBitmapFlags.ByteOrder32Big | CGBitmapFlags.PremultipliedLast);
                using CGImage? image = context.ToImage();
                if (image == null)
                {
                    return;
                }

                using NSImage cursorImage = new(image, new CGSize(width / scale, height / scale));
                cursor = new NSCursor(cursorImage, new CoreGraphics.CGPoint(hotSpotX / scale, hotSpotY / scale));
                cursorCache.Add(key, cursor);
            }

            customCursor = cursor;
            DiscardCursorRects();
            ResetCursorRects();
        }

        public override void DidChangeBackingProperties()
        {
            base.DidChangeBackingProperties();
            UpdateLayerScale();
            CursorRefreshRequested?.Invoke();
            DrawableSizeChanged?.Invoke(DrawableSize);
        }

        public override void ResetCursorRects()
        {
            base.ResetCursorRects();
            if (customCursor != null)
            {
                AddCursorRect(Bounds, customCursor);
            }
        }

        public override void MouseMoved(NSEvent theEvent)
        {
            UpdateMousePosition(theEvent);
        }

        public override void MouseDragged(NSEvent theEvent)
        {
            UpdateMousePosition(theEvent);
        }

        public override void RightMouseDragged(NSEvent theEvent)
        {
            UpdateMousePosition(theEvent);
        }

        public override void MouseDown(NSEvent theEvent)
        {
            EnsureFirstResponder();
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseButton(x, y, false, true);
        }

        public override void MouseUp(NSEvent theEvent)
        {
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseButton(x, y, false, false);
        }

        public override void RightMouseDown(NSEvent theEvent)
        {
            EnsureFirstResponder();
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseButton(x, y, true, true);
        }

        public override void RightMouseUp(NSEvent theEvent)
        {
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseButton(x, y, true, false);
        }

        public override void OtherMouseDown(NSEvent theEvent)
        {
            if (theEvent.ButtonNumber is < 2 or > 4) return;
            EnsureFirstResponder();
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseButton(x, y, theEvent.ButtonNumber switch { 3 => UI.UiPointerButton.XButton1, 4 => UI.UiPointerButton.XButton2, _ => UI.UiPointerButton.Middle }, true);
        }

        public override void OtherMouseUp(NSEvent theEvent)
        {
            if (theEvent.ButtonNumber is < 2 or > 4) return;
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseButton(x, y, theEvent.ButtonNumber switch { 3 => UI.UiPointerButton.XButton1, 4 => UI.UiPointerButton.XButton2, _ => UI.UiPointerButton.Middle }, false);
        }

        public override void OtherMouseDragged(NSEvent theEvent)
        {
            if (theEvent.ButtonNumber is >= 2 and <= 4) UpdateMousePosition(theEvent);
        }

        public override void ScrollWheel(NSEvent theEvent)
        {
            UpdateMousePosition(theEvent);
            inputSource.OnMouseWheel((float)theEvent.ScrollingDeltaY, -(float)theEvent.ScrollingDeltaX, theEvent.HasPreciseScrollingDeltas);
        }

        public override void KeyDown(NSEvent theEvent)
        {
            if (IsCommandQuit(theEvent))
            {
                NSApplication.SharedApplication.Terminate(null);
                return;
            }

            if (!theEvent.IsARepeat)
            {
                imeConsumedKeys.Remove(theEvent.KeyCode);
            }

            if (textInput?.Enabled == true)
            {
                // 参照 Godot 的 godot_content_view.mm：组合输入拥有按键，包含开始、确认和取消的那一次。
                // 先让 AppKit 解释事件，避免将无法撤回的按键快照提前放入游戏队列。
                compositionHandledKeyEvent = HasMarkedText;
                if (!compositionHandledKeyEvent && IsTextInputShortcut(theEvent))
                {
                    inputSource.OnKeyDown(theEvent.KeyCode, theEvent.CharactersIgnoringModifiers);
                    return;
                }

                interpretingKeyEvent = true;
                try
                {
                    InterpretKeyEvents([theEvent]);
                }
                finally
                {
                    interpretingKeyEvent = false;
                }

                if (compositionHandledKeyEvent)
                {
                    imeConsumedKeys.Add(theEvent.KeyCode);
                }

                if (!imeConsumedKeys.Contains(theEvent.KeyCode))
                {
                    inputSource.OnKeyDown(theEvent.KeyCode, theEvent.CharactersIgnoringModifiers);
                }
            }
            else
            {
                if (!imeConsumedKeys.Contains(theEvent.KeyCode))
                {
                    inputSource.OnKeyDown(theEvent.KeyCode, theEvent.CharactersIgnoringModifiers);
                }

                DispatchTextInput(theEvent);
            }
        }

        public override void KeyUp(NSEvent theEvent)
        {
            imeConsumedKeys.Remove(theEvent.KeyCode);
            // 未传递过按下的键不会产生松开快照；已传递的键仍须释放，避免卡键。
            inputSource.OnKeyUp(theEvent.KeyCode, theEvent.CharactersIgnoringModifiers);
        }

        public override void FlagsChanged(NSEvent theEvent)
        {
            inputSource.OnFlagsChanged(theEvent.KeyCode, theEvent.ModifierFlags);
        }

        public override bool PerformKeyEquivalent(NSEvent theEvent)
        {
            if (IsCommandQuit(theEvent))
            {
                NSApplication.SharedApplication.Terminate(null);
                return true;
            }

            return base.PerformKeyEquivalent(theEvent);
        }

        [Export("setMarkedText:selectedRange:replacementRange:")]
        public void SetMarkedText(NSObject value, NSRange selectedRange, NSRange replacementRange)
        {
            if (interpretingKeyEvent)
            {
                compositionHandledKeyEvent = true;
            }

            markedText = GetTextInputString(value);
            int selectionStart = selectedRange.Location == NSRange.NotFound ? markedText.Length : selectedRange.Location >= (nint)markedText.Length ? markedText.Length : (int)selectedRange.Location;
            int availableLength = markedText.Length - selectionStart;
            int selectionLength = selectedRange.Length >= (nint)availableLength ? availableLength : (int)selectedRange.Length;
            textInput?.OnTextComposition(markedText, selectionStart, selectionLength);
            if (markedText.Length == 0)
            {
                UnmarkText();
            }
        }

        [Export("unmarkText")]
        public void UnmarkText()
        {
            if (interpretingKeyEvent && HasMarkedText)
            {
                compositionHandledKeyEvent = true;
            }

            markedText = string.Empty;
            textInput?.OnTextComposition(string.Empty, 0, 0);
        }

        [Export("insertText:replacementRange:")]
        public void InsertText(NSObject value, NSRange replacementRange)
        {
            string text = FilterCommittedText(GetTextInputString(value));
            UnmarkText();
            if (!string.IsNullOrEmpty(text))
            {
                textInput?.OnTextInput(text);
            }
        }

        [Export("insertText:")]
        public void InsertText(NSObject value)
        {
            InsertText(value, new NSRange(NSRange.NotFound, 0));
        }

        [Export("attributedSubstringForProposedRange:actualRange:")]
        public NSAttributedString? GetAttributedSubstring(NSRange range, out NSRange actualRange)
        {
            actualRange = range;
            return null;
        }

        [Export("characterIndexForPoint:")]
        public nuint GetCharacterIndex(CoreGraphics.CGPoint point)
        {
            return 0;
        }

        [Export("firstRectForCharacterRange:actualRange:")]
        public CGRect GetFirstRect(NSRange range, out NSRange actualRange)
        {
            actualRange = range;
            TextInputRectangle caret = textInput?.CaretRectangle ?? default;
            double widthScale = Bounds.Width <= 0 ? 1.0 : DrawableSize.Width / Bounds.Width;
            double heightScale = Bounds.Height <= 0 ? 1.0 : DrawableSize.Height / Bounds.Height;
            CGRect viewRectangle = new(caret.X / widthScale, Bounds.Height - ((caret.Y + Math.Max(1, caret.Height)) / heightScale), Math.Max(1, caret.Width) / widthScale, Math.Max(1, caret.Height) / heightScale);
            CGRect windowRectangle = ConvertRectToView(viewRectangle, null);
            return Window?.ConvertRectToScreen(windowRectangle) ?? CGRect.Empty;
        }

        internal void CancelTextComposition()
        {
            UnmarkText();
            NSTextInputContext.CurrentInputContext?.DiscardMarkedText();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && localKeyboardMonitor != null)
            {
                NSEvent.RemoveMonitor(localKeyboardMonitor);
                localKeyboardMonitor.Dispose();
                localKeyboardMonitor = null;
            }

            if (disposing)
            {
                RemoveGestureRecognizer(directTouchRecognizer);
                directTouchRecognizer.Dispose();
                inputSource.CancelTouches();
                foreach (NSCursor cursor in cursorCache.Values)
                {
                    cursor.Dispose();
                }

                cursorCache.Clear();
                customCursor = null;
            }

            base.Dispose(disposing);
        }

        private nfloat GetBackingScaleFactor()
        {
            nfloat scale = Window?.BackingScaleFactor ?? NSScreen.MainScreen?.BackingScaleFactor ?? 1;
            return scale > 0 ? scale : 1;
        }

        private void UpdateLayerScale()
        {
            if (Layer != null)
            {
                Layer.ContentsScale = GetBackingScaleFactor();
            }
        }

        private NSEvent HandleLocalKeyboardEvent(NSEvent theEvent)
        {
            if (!IsKeyboardEventForThisWindow(theEvent) || IsCommandQuit(theEvent))
            {
                return theEvent;
            }

            switch (theEvent.Type)
            {
                case NSEventType.KeyDown:
                    if (textInput?.Enabled == true)
                    {
                        // 统一入口，禁止监听器绕过 IME 或让 responder 再次处理同一个事件。
                        KeyDown(theEvent);
                        return null!;
                    }

                    if (Window?.FirstResponder != this)
                    {
                        KeyDown(theEvent);
                    }

                    break;
                case NSEventType.KeyUp:
                    KeyUp(theEvent);
                    break;
                case NSEventType.FlagsChanged:
                    inputSource.OnFlagsChanged(theEvent.KeyCode, theEvent.ModifierFlags);
                    break;
            }

            return theEvent;
        }

        private static bool IsTextInputShortcut(NSEvent theEvent)
        {
            if ((theEvent.ModifierFlags & NSEventModifierMask.CommandKeyMask) == 0 || string.IsNullOrEmpty(theEvent.CharactersIgnoringModifiers))
            {
                return false;
            }

            char shortcut = char.ToUpperInvariant(theEvent.CharactersIgnoringModifiers[0]);
            return shortcut is 'A' or 'C' or 'V' or 'X' or 'Z' or 'Y';
        }

        private bool IsKeyboardEventForThisWindow(NSEvent theEvent)
        {
            NSWindow? window = Window;
            if (window == null)
            {
                return false;
            }

            NSWindow? eventWindow = theEvent.Window;
            NSWindow? keyWindow = NSApplication.SharedApplication.KeyWindow;
            return eventWindow?.WindowNumber == window.WindowNumber || eventWindow == null && keyWindow?.WindowNumber == window.WindowNumber;
        }

        private void UpdateMousePosition(NSEvent theEvent)
        {
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseMove(x, y);
        }

        private void EnsureFirstResponder()
        {
            Window?.MakeFirstResponder(this);
        }

        internal void PrepareForDirectTouch()
        {
            if (OperatingSystem.IsMacOSVersionAtLeast(14))
            {
                NSApplication.SharedApplication.Activate();
            }
            else
            {
                NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
            }

            Window?.MakeKeyAndOrderFront(null);
            EnsureFirstResponder();
        }

        internal void CancelDirectTouch()
        {
            // 同时丢弃尚未送达 action 的采样，防止失焦后出现延迟点击。
            directTouchRecognizer.CancelInput();
        }

        internal InputPoint GetTouchPosition(CGPoint point)
        {
            double x = point.X - Bounds.X;
            double y = IsFlipped ? point.Y - Bounds.Y : Bounds.Y + Bounds.Height - point.Y;
            CGSize drawable = DrawableSize;
            return MacOSInputSource.MapTouchPosition(x, y, Bounds.Width, Bounds.Height, drawable.Width, drawable.Height);
        }

        private (int x, int y) GetDrawablePoint(NSEvent theEvent)
        {
            CoreGraphics.CGPoint point = ConvertPointFromView(theEvent.LocationInWindow, null);
            double widthScale = Bounds.Width <= 0 ? 1.0 : DrawableSize.Width / Bounds.Width;
            double heightScale = Bounds.Height <= 0 ? 1.0 : DrawableSize.Height / Bounds.Height;
            int x = (int)Math.Round(point.X * widthScale);
            int y = (int)Math.Round((Bounds.Height - point.Y) * heightScale);
            return (x, y);
        }

        private void DispatchTextInput(NSEvent theEvent)
        {
            const NSEventModifierMask shortcutModifiers = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask;
            if ((theEvent.ModifierFlags & shortcutModifiers) != 0)
            {
                return;
            }

            string? characters = theEvent.Characters;
            if (string.IsNullOrEmpty(characters))
            {
                return;
            }

            char[] committedCharacters = new char[characters.Length];
            int committedCharacterCount = 0;
            foreach (char character in characters)
            {
                if (!char.IsControl(character))
                {
                    committedCharacters[committedCharacterCount++] = character;
                }
            }

            if (committedCharacterCount > 0)
            {
                textInput?.OnTextInput(new string(committedCharacters, 0, committedCharacterCount));
            }
        }

        private static string GetTextInputString(NSObject value)
        {
            return value switch
            {
                NSAttributedString attributedString => attributedString.Value ?? string.Empty,
                NSString nativeString => nativeString.ToString(),
                _ => value?.ToString() ?? string.Empty
            };
        }

        private static string FilterCommittedText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            char[] committedCharacters = new char[text.Length];
            int committedCharacterCount = 0;
            foreach (char character in text)
            {
                if (character is >= '\uF700' and <= '\uF8FF' || char.IsControl(character) && character is not '\r' and not '\n' and not '\t')
                {
                    continue;
                }

                committedCharacters[committedCharacterCount++] = character;
            }

            return committedCharacterCount == 0 ? string.Empty : new string(committedCharacters, 0, committedCharacterCount);
        }

        private static bool IsCommandQuit(NSEvent theEvent)
        {
            return theEvent.KeyCode == 12 && (theEvent.ModifierFlags & NSEventModifierMask.CommandKeyMask) != 0;
        }
    }
}
