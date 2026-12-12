using WindEngine.Input;
namespace WindEngine.Platforms.macOS.Input
{
    using AppKit;
    using CoreGraphics;
    using CGPoint = CoreGraphics.CGPoint;
    using Foundation;
    using ObjCRuntime;
    using WindEngine;
    using System.Collections.Generic;

    // 直接转发每根手指，不等待点击/拖动阈值，也不把多根手指合并为手势中心。
    internal sealed class MacOSDirectTouchRecognizer : NSGestureRecognizer
    {
        private readonly MacOSGameView gameView;
        private readonly MacOSInputSource inputSource;
        private readonly HashSet<NSObject> contacts = [];
        private readonly Queue<TouchSample> pendingTouches = [];
        private CGPoint lastLocation;
        public MacOSDirectTouchRecognizer(MacOSGameView gameView, MacOSInputSource inputSource)
        {
            this.gameView = gameView;
            this.inputSource = inputSource;
            Target = this;
            Action = new Selector("dispatchTouches:");
            this.SetAllowedTouchTypes(NSTouchTypeMask.Direct);
            // 此委托筛选 NSEvent 的鼠标/键盘流；直接触点由 ShouldReceiveTouch 单独筛选。
            ShouldAttemptToRecognize = (_, _) => false;
            ShouldReceiveTouch = (_, touch) => touch.GetTouchType() == NSTouchType.Direct;
        }

        public override void TouchesBegan(NSEvent theEvent)
        {
            base.TouchesBegan(theEvent);
            CaptureTouches(theEvent, NSTouchPhase.Began);
            State = State == NSGestureRecognizerState.Possible ? NSGestureRecognizerState.Began : NSGestureRecognizerState.Changed;
        }

        public override void TouchesMoved(NSEvent theEvent)
        {
            base.TouchesMoved(theEvent);
            CaptureTouches(theEvent, NSTouchPhase.Moved);
            State = NSGestureRecognizerState.Changed;
        }

        public override void TouchesEnded(NSEvent theEvent)
        {
            base.TouchesEnded(theEvent);
            CaptureTouches(theEvent, NSTouchPhase.Ended);
            State = contacts.Count == 0 ? NSGestureRecognizerState.Ended : NSGestureRecognizerState.Changed;
        }

        public override void TouchesCancelled(NSEvent theEvent)
        {
            base.TouchesCancelled(theEvent);
            CaptureTouches(theEvent, NSTouchPhase.Cancelled);
            contacts.Clear();
            State = NSGestureRecognizerState.Cancelled;
        }

        public override CGPoint LocationInView(NSView? view)
        {
            return gameView.ConvertPointToView(lastLocation, view);
        }

        public override void Reset()
        {
            base.Reset();
            ClearTouches();
        }

        internal void CancelInput()
        {
            Enabled = false;
            ClearTouches();
            Enabled = true;
        }

        private void ClearTouches()
        {
            contacts.Clear();
            pendingTouches.Clear();
            inputSource.CancelTouches();
            lastLocation = default;
        }

        private void CaptureTouches(NSEvent theEvent, NSTouchPhase phase)
        {
            using NSSet touches = theEvent.TouchesMatchingPhase(phase, gameView);
            foreach (NSTouch touch in touches)
            {
                if (touch.GetTouchType() != NSTouchType.Direct)
                {
                    continue;
                }

                // identity 按 NSObject 的原生相等性匹配；不能依赖每次 NSTouch 包装对象的地址。
                NSObject identity = touch.Identity;
                lastLocation = touch.GetLocation(gameView);
                if (phase == NSTouchPhase.Began)
                {
                    contacts.Add(identity);
                }
                else if (phase == NSTouchPhase.Ended)
                {
                    contacts.Remove(identity);
                }

                pendingTouches.Enqueue(new TouchSample(identity, gameView.GetTouchPosition(lastLocation), phase));
            }
        }

        // AppKit 确认识别后才交给游戏；保留全部采样，避免一次 action 合并掉快速按下/抬起。
        [Export("dispatchTouches:")]
        private void DispatchTouches(NSGestureRecognizer recognizer)
        {
            while (pendingTouches.TryDequeue(out TouchSample touch))
            {
                switch (touch.Phase)
                {
                    case NSTouchPhase.Began:
                        gameView.PrepareForDirectTouch();
                        inputSource.OnTouchBegan(touch.Identity, touch.Position);
                        break;
                    case NSTouchPhase.Moved:
                        inputSource.OnTouchMoved(touch.Identity, touch.Position);
                        break;
                    case NSTouchPhase.Ended:
                        inputSource.OnTouchEnded(touch.Identity, touch.Position);
                        break;
                    case NSTouchPhase.Cancelled:
                        inputSource.OnTouchCancelled(touch.Identity);
                        break;
                }
            }
        }

        private readonly record struct TouchSample(NSObject Identity, InputPoint Position, NSTouchPhase Phase);
    }
}
