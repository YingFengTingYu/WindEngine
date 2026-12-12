using WindEngine.Text.Unicode;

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
        internal NSObject? AccessibilityTreeFocus { get; set; }
        public override NSObject? GetAccessibilityFocusedUIElement() =>
            AccessibilityTreeFocus ?? base.GetAccessibilityFocusedUIElement();
        private readonly MacOSTextInputHandler textInput;
        private readonly MacOSInputSource inputSource;
        private readonly MacOSDirectTouchRecognizer directTouchRecognizer;
        private NSObject? localKeyboardMonitor;
        private readonly Dictionary<(byte[] Rgba, int Width, int Height, int HotSpotX, int HotSpotY, nfloat Scale), NSCursor> cursorCache = [];
        private NSCursor? customCursor;
        private (int Start, int End, string Text)? preedit;
        private NSRange markedRange;
        private NSRange markedSelection;
        private readonly HashSet<ushort> imeConsumedKeys = [];
        private bool interpretingKeyEvent;
        private bool compositionHandledKeyEvent;
        private bool discardingMarkedText;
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
        public bool HasMarkedText => preedit.HasValue;

        [Export("markedRange")]
        public NSRange MarkedRange => HasMarkedText ? markedRange : new(NSRange.NotFound, 0);

        [Export("selectedRange")]
        public NSRange SelectedRange => HasMarkedText ? markedSelection : textInput is { Enabled: true } handler
            ? new(handler.State.SelectionStart, handler.State.SelectionEnd - handler.State.SelectionStart)
            : new(NSRange.NotFound, 0);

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
            inputSource.OnMouseButton(x, y, theEvent.ButtonNumber switch { 3 => UI.Input.UiPointerButton.XButton1, 4 => UI.Input.UiPointerButton.XButton2, _ => UI.Input.UiPointerButton.Middle }, true);
        }

        public override void OtherMouseUp(NSEvent theEvent)
        {
            if (theEvent.ButtonNumber is < 2 or > 4) return;
            (int x, int y) = GetDrawablePoint(theEvent);
            inputSource.OnMouseButton(x, y, theEvent.ButtonNumber switch { 3 => UI.Input.UiPointerButton.XButton1, 4 => UI.Input.UiPointerButton.XButton2, _ => UI.Input.UiPointerButton.Middle }, false);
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
            if (discardingMarkedText) return;

            if (interpretingKeyEvent)
            {
                compositionHandledKeyEvent = true;
            }

            string text = GetTextInputString(value);
            if (text.Length == 0)
            {
                UnmarkText();
                return;
            }

            NSRange range = ResolveReplacementRange(replacementRange);
            if (ReplaceNativeRange(range, text) is not { } replacement) return;

            int start = (int)range.Location;
            int selectionStart = selectedRange.Location == NSRange.NotFound ? text.Length : (int)Math.Clamp(selectedRange.Location, 0, text.Length);
            int selectionLength = (int)Math.Clamp(selectedRange.Length, 0, text.Length - selectionStart);
            TextCompositionEventArgs composition = new(replacement.Text, start - replacement.Start + selectionStart, selectionLength)
            {
                ReplacementRange = (replacement.Start, replacement.End)
            };

            preedit = replacement;
            markedRange = new(start, text.Length);
            markedSelection = new(replacement.Start + composition.SelectionStart, composition.SelectionLength);
            textInput?.OnTextComposition(composition);
        }

        [Export("unmarkText")]
        public void UnmarkText()
        {
            if (interpretingKeyEvent && HasMarkedText)
            {
                compositionHandledKeyEvent = true;
            }

            preedit = null;
            textInput?.OnTextComposition(string.Empty, 0, 0);
        }

        [Export("insertText:replacementRange:")]
        public void InsertText(NSObject value, NSRange replacementRange)
        {
            if (discardingMarkedText) return;

            string input = GetTextInputString(value);
            string text = FilterCommittedText(input);
            bool explicitRange = replacementRange.Location != NSRange.NotFound;
            if ((!explicitRange && !HasMarkedText) || (text.Length == 0 && (!explicitRange || input.Length != 0)))
            {
                UnmarkText();
                if (text.Length != 0) textInput?.OnTextInput(text);
                return;
            }

            NSRange range = ResolveReplacementRange(replacementRange);
            if (ReplaceNativeRange(range, text) is not { } replacement) return;

            var (anchor, caret) = SelectionAfterReplacement(range, text.Length);
            bool replacesSelection = !explicitRange && textInput is { State: var state } &&
                replacement.Start == state.SelectionStart && replacement.End == state.SelectionEnd && replacement.Text == text;
            if (interpretingKeyEvent) compositionHandledKeyEvent = true;
            UnmarkText();
            if (replacesSelection)
                textInput?.OnTextInput(text);
            else
                textInput?.OnTextEdit(TextInputEdit.ReplaceRange(replacement.Start, replacement.End, replacement.Text, anchor, caret));
        }

        [Export("insertText:")]
        public void InsertText(NSObject value)
        {
            InsertText(value, new NSRange(NSRange.NotFound, 0));
        }

        [Export("attributedSubstringForProposedRange:actualRange:")]
        public NSAttributedString? GetAttributedSubstring(NSRange range, out NSRange actualRange)
        {
            actualRange = new(NSRange.NotFound, 0);
            if (textInput is not { Enabled: true, State.IsSecure: false }) return null;

            string document = GetNativeDocument();
            if (GetQueryRange(document, range) is not { } query) return null;
            actualRange = new(query.Start, query.End - query.Start);
            return new NSAttributedString(document[query.Start..query.End]);
        }

        [Export("characterIndexForPoint:")]
        public nuint GetCharacterIndex(CoreGraphics.CGPoint point)
        {
            if (Window is not { } window || textInput is not { Enabled: true, State.Geometry: { } geometry })
                return (nuint)NSRange.NotFound;

            CGPoint local = ConvertPointFromView(window.ConvertPointFromScreen(point), null);
            var (scaleX, scaleY) = GetDrawableScale();
            double y = IsFlipped ? local.Y - Bounds.Y : Bounds.Y + Bounds.Height - local.Y;
            int index = geometry.CharacterIndexAt((local.X - Bounds.X) * scaleX, y * scaleY);
            return index < 0 ? (nuint)NSRange.NotFound : (nuint)index;
        }

        [Export("firstRectForCharacterRange:actualRange:")]
        public CGRect GetFirstRect(NSRange range, out NSRange actualRange)
        {
            actualRange = new(NSRange.NotFound, 0);
            if (Window is not { } window || textInput is not { Enabled: true, State: var state } ||
                GetQueryRange(GetNativeDocument(), range) is not { } query) return CGRect.Empty;

            TextInputRectangle rectangle;
            int start = query.Start, end;
            if (state.Geometry?.FirstRectangle(query.Start, query.End) is { } geometry)
                (rectangle, end) = geometry;
            else
            {
                // Standalone text clients may supply only their current caret rectangle.
                start = HasMarkedText ? (int)(markedSelection.Location + markedSelection.Length) : state.SelectionCaret;
                (rectangle, end) = (state.CaretRectangle, start);
            }

            actualRange = new(start, end - start);
            var (scaleX, scaleY) = GetDrawableScale();
            double height = rectangle.Height / scaleY;
            double y = IsFlipped ? Bounds.Y + rectangle.Y / scaleY : Bounds.Y + Bounds.Height - rectangle.Y / scaleY - height;
            double width = start == end ? 0 : rectangle.Width / scaleX;
            var viewRectangle = new CGRect(Bounds.X + rectangle.X / scaleX, y, width, height);
            return window.ConvertRectToScreen(ConvertRectToView(viewRectangle, null));
        }

        private (double X, double Y) GetDrawableScale()
        {
            CGSize drawable = DrawableSize;
            return (Bounds.Width > 0 && drawable.Width > 0 ? drawable.Width / Bounds.Width : 1,
                Bounds.Height > 0 && drawable.Height > 0 ? drawable.Height / Bounds.Height : 1);
        }

        private static (int Start, int End)? GetQueryRange(string document, NSRange range)
        {
            if (range.Location < 0 || range.Location > document.Length || range.Length < 0 ||
                (range.Length > 0 && range.Location == document.Length)) return null;

            int start = (int)range.Location;
            int end = start + (int)Math.Min(range.Length, document.Length - start);
            if (start == document.Length) return (start, end);
            int[] boundaries = UnicodeBreaks.Starts(document);
            int first = Array.BinarySearch(boundaries, start);
            start = boundaries[first < 0 ? ~first - 1 : first];
            if (range.Length == 0) return (start, start);
            int last = Array.BinarySearch(boundaries, end);
            if (last < 0) last = ~last;
            return (start, last < boundaries.Length ? boundaries[last] : document.Length);
        }

        private string GetNativeDocument()
        {
            string committed = textInput?.State.Text ?? string.Empty;
            return preedit is { } marked
                ? string.Concat(committed.AsSpan(0, marked.Start), marked.Text.AsSpan(), committed.AsSpan(marked.End))
                : committed;
        }

        internal void CancelTextComposition()
        {
            if (!HasMarkedText) return;

            discardingMarkedText = true;
            try
            {
                UnmarkText();
                InputContext?.DiscardMarkedText();
            }
            finally
            {
                discardingMarkedText = false;
            }
        }

        private NSRange ResolveReplacementRange(NSRange range)
            => range.Location != NSRange.NotFound ? range : HasMarkedText ? MarkedRange : SelectedRange;

        private (int Start, int End, string Text)? ReplaceNativeRange(NSRange range, string value)
        {
            if (preedit is { } previous && range.Location == previous.Start && range.Length == previous.Text.Length)
                return (previous.Start, previous.End, value);

            string document = GetNativeDocument();
            if (range.Location < 0 || range.Location > document.Length || range.Length < 0 || range.Length > document.Length - range.Location)
                return null;

            int start = (int)range.Location, end = start + (int)range.Length;
            if (TextInputState.NormalizeUtf16Index(document, start) != start || TextInputState.NormalizeUtf16Index(document, end) != end)
                return null;
            if (preedit is not { } composition) return (start, end, value);

            // AppKit ranges refer to the document with its preedit. Combine the two
            // transient replacements so the engine can preview or commit one edit.
            int combinedStart = Math.Min(start, composition.Start);
            int combinedEnd = Math.Max(end, composition.Start + composition.Text.Length);
            string replacement = string.Concat(document.AsSpan(combinedStart, start - combinedStart), value.AsSpan(),
                document.AsSpan(end, combinedEnd - end));
            return (combinedStart, combinedEnd - composition.Text.Length + (composition.End - composition.Start), replacement);
        }

        private (int Anchor, int Caret) SelectionAfterReplacement(NSRange range, int length)
        {
            int anchor = HasMarkedText ? (int)markedSelection.Location : textInput?.State.SelectionAnchor ?? 0;
            int caret = HasMarkedText ? anchor + (int)markedSelection.Length : textInput?.State.SelectionCaret ?? 0;
            int start = (int)range.Location, end = start + (int)range.Length;
            int selectionStart = Math.Min(anchor, caret), selectionEnd = Math.Max(anchor, caret);
            if (selectionEnd <= start && selectionStart < start) return (anchor, caret);
            if (selectionStart >= end && selectionEnd > end)
            {
                int delta = length - (int)range.Length;
                return (anchor + delta, caret + delta);
            }

            return (start + length, start + length);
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
