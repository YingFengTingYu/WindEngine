namespace WindEngine.Platforms.MacCatalyst.Input
{
    using CoreGraphics;
    using Foundation;
    using Metal;
    using MetalKit;
    using ObjCRuntime;
    using UIKit;

    internal sealed class MacCatalystMetalView : MTKView
    {
        private const double MaximumDrawableScale = 2.0;
        private readonly MacCatalystInputSource inputSource;
        private readonly MacCatalystNativeTextInputHandler textInputHandler;
        private readonly MacCatalystPointerCursor cursor;
        private UIHoverGestureRecognizer? cursorHoverRecognizer;
        private UIHoverGestureRecognizer? pencilHoverRecognizer;
        private UIPanGestureRecognizer? scrollRecognizer;
        public MacCatalystMetalView(CGRect frame, IMTLDevice device, MacCatalystInputSource inputSource, MacCatalystNativeTextInputHandler textInputHandler) : base(frame, device)
        {
            this.inputSource = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
            this.textInputHandler = textInputHandler ?? throw new ArgumentNullException(nameof(textInputHandler));
            UserInteractionEnabled = true;
            MultipleTouchEnabled = true;
            pencilHoverRecognizer = new UIHoverGestureRecognizer(this, new Selector("handlePencilHover:"))
            {
                AllowedTouchTypes = [NSNumber.FromInt32((int)UITouchType.Stylus)],
                CancelsTouchesInView = false
            };
            AddGestureRecognizer(pencilHoverRecognizer);
            cursorHoverRecognizer = new UIHoverGestureRecognizer(this, new Selector("handleCursorHover:"))
            {
                AllowedTouchTypes = [NSNumber.FromInt32((int)UITouchType.IndirectPointer)],
                CancelsTouchesInView = false
            };
            AddGestureRecognizer(cursorHoverRecognizer);
            scrollRecognizer = new UIPanGestureRecognizer(this, new Selector("handleScroll:"))
            {
                AllowedTouchTypes = [],
                AllowedScrollTypesMask = UIScrollTypeMask.All,
                CancelsTouchesInView = false,
                ShouldRecognizeSimultaneously = (_, _) => true
            };
            AddGestureRecognizer(scrollRecognizer);
            ContentScaleFactor = (nfloat)Math.Min((double)UIScreen.MainScreen.NativeScale, MaximumDrawableScale);
            cursor = new MacCatalystPointerCursor(this);
        }

        public override bool CanBecomeFirstResponder => true;

        public override void MovedToWindow()
        {
            base.MovedToWindow();
            BecomeFirstResponder();
        }

        internal void SetSystemCursor(WindEngine.Input.MouseCursorType cursorType)
        {
            cursor.SetSystemCursor(cursorType);
        }

        internal void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY)
        {
            cursor.SetCursorRgba(rgba, width, height, hotSpotX, hotSpotY);
        }

        public override void TouchesBegan(NSSet touches, UIEvent? evt)
        {
            foreach (NSObject item in touches)
            {
                if (item is UITouch touch)
                {
                    inputSource.OnTouchBegan(touch, this, evt);
                }
            }
        }

        public override void TouchesMoved(NSSet touches, UIEvent? evt)
        {
            foreach (NSObject item in touches)
            {
                if (item is UITouch touch)
                {
                    inputSource.OnTouchMoved(touch, this, evt);
                }
            }
        }

        public override void TouchesEnded(NSSet touches, UIEvent? evt)
        {
            foreach (NSObject item in touches)
            {
                if (item is UITouch touch)
                {
                    inputSource.OnTouchEnded(touch, this);
                }
            }
        }

        public override void TouchesCancelled(NSSet touches, UIEvent? evt)
        {
            foreach (NSObject item in touches)
            {
                if (item is UITouch touch)
                {
                    inputSource.OnTouchCancelled(touch, this);
                }
            }
        }

        public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent? evt)
        {
            if (DispatchPresses(presses, true))
            {
                return;
            }

            base.PressesBegan(presses, evt!);
        }

        public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent? evt)
        {
            if (DispatchPresses(presses, false))
            {
                return;
            }

            base.PressesEnded(presses, evt!);
        }

        public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent? evt)
        {
            DispatchPresses(presses, false);
            base.PressesCancelled(presses, evt!);
        }

        private bool DispatchPresses(NSSet<UIPress> presses, bool pressed)
        {
            bool handled = false;
            foreach (UIPress press in presses)
            {
                UIKey? key = press.Key;
                if (key == null)
                {
                    continue;
                }

                // Command 组合键交给系统菜单和文本编辑的响应链。
                if ((key.ModifierFlags & UIKeyModifierFlags.Command) != 0)
                {
                    continue;
                }

                // 原生文本视图负责编辑和 IME 确认，不能再将同一次按下发送给游戏。
                if (!textInputHandler.Enabled || !pressed)
                {
                    inputSource.OnKey(key, pressed);
                }

                handled |= !textInputHandler.Enabled;
            }

            return handled;
        }

        [Export("handlePencilHover:")]
        private void HandlePencilHover(UIHoverGestureRecognizer recognizer)
        {
            HandlePointerHover(recognizer, UITouchType.Stylus);
        }

        [Export("handleCursorHover:")]
        private void HandleCursorHover(UIHoverGestureRecognizer recognizer)
        {
            HandlePointerHover(recognizer, UITouchType.IndirectPointer);
        }

        private void HandlePointerHover(UIHoverGestureRecognizer recognizer, UITouchType pointerType)
        {
            if (recognizer.State is UIGestureRecognizerState.Began or UIGestureRecognizerState.Changed)
            {
                CGPoint location = recognizer.LocationInView(this);
                inputSource.OnPointerHover(location, this, pointerType);
                return;
            }

            if (recognizer.State is UIGestureRecognizerState.Ended or UIGestureRecognizerState.Cancelled)
            {
                inputSource.OnPointerHoverEnded(recognizer.LocationInView(this), this, pointerType);
            }
        }

        [Export("handleScroll:")]
        private void HandleScroll(UIPanGestureRecognizer recognizer)
        {
            if (recognizer.State is UIGestureRecognizerState.Began or UIGestureRecognizerState.Changed or UIGestureRecognizerState.Ended)
            {
                CGPoint translation = recognizer.TranslationInView(this);
                inputSource.OnMouseScroll(recognizer.LocationInView(this), this, (double)translation.Y, (double)translation.X);
            }

            recognizer.SetTranslation(CGPoint.Empty, this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (scrollRecognizer != null)
                {
                    RemoveGestureRecognizer(scrollRecognizer);
                    scrollRecognizer.Dispose();
                    scrollRecognizer = null;
                }

                if (pencilHoverRecognizer != null)
                {
                    RemoveGestureRecognizer(pencilHoverRecognizer);
                    pencilHoverRecognizer.Dispose();
                    pencilHoverRecognizer = null;
                }

                cursor.Dispose();
                if (cursorHoverRecognizer != null)
                {
                    RemoveGestureRecognizer(cursorHoverRecognizer);
                    cursorHoverRecognizer.Dispose();
                    cursorHoverRecognizer = null;
                }
            }

            base.Dispose(disposing);
        }
    }
}
