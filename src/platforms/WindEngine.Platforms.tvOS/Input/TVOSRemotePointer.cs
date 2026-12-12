using WindEngine.Input;
namespace WindEngine.Platforms.tvOS.Input
{
    using WindEngine;

    // 设备层提供触面绝对位置；这里生成相对鼠标位移及有序按键边沿。
    internal readonly record struct TVOSRemoteState(bool Analog, bool Touching, float X, float Y, bool Select, bool Cancel, bool Menu);
    internal sealed class TVOSRemotePointer
    {
        private readonly Queue<InputEvent> events = [];
        private TVOSRemoteState previous;
        private InputPoint touchOrigin;
        private bool tracking;
        private bool dragging;
        private bool waitForRelease = true;
        private bool enabled;
        private int width = 1920;
        private int height = 1080;
        private bool positioned;
        public InputPoint Position { get; private set; } = new(960, 540);
        public bool Active { get; private set; }
        public InputMouseState MouseState => new(Position, previous.Select && !waitForRelease ? InputButtonState.Pressed : InputButtonState.Released, previous.Cancel && !waitForRelease ? InputButtonState.Pressed : InputButtonState.Released, 0);

        public void Resize(int newWidth, int newHeight)
        {
            if (newWidth <= 1 || newHeight <= 1)
            {
                return;
            }

            Position = positioned ? new InputPoint(Position.X * newWidth / width, Position.Y * newHeight / height) : new InputPoint(newWidth / 2f, newHeight / 2f);
            width = newWidth;
            height = newHeight;
            positioned = true;
            tracking = false;
            if (Active)
            {
                QueueMouse();
            }
        }

        public void SetEnabled(bool value)
        {
            if (enabled != value)
            {
                enabled = value;
                Suspend();
            }
        }

        public void Suspend()
        {
            Reset();
            events.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
            events.Enqueue(InputEvent.Keyboard(InputKeyboardState.Empty));
        }

        public void Reset()
        {
            events.Clear();
            Active = false;
            tracking = false;
            dragging = false;
            waitForRelease = true;
            previous = default;
        }

        public bool TryDequeue(out InputEvent inputEvent) => events.TryDequeue(out inputEvent);
        public void Submit(TVOSRemoteState state)
        {
            if (!enabled)
            {
                return;
            }

            if (waitForRelease)
            {
                previous = state;
                tracking = false;
                if (!state.Select && !state.Cancel && !state.Menu && (state.Analog || (state.X == 0 && state.Y == 0)))
                {
                    waitForRelease = false;
                }

                return;
            }

            bool buttonsChanged = state.Select != previous.Select || state.Cancel != previous.Cancel;
            bool menuChanged = state.Menu != previous.Menu;
            bool contact = state.Analog && state.Touching;
            if (contact)
            {
                if (!tracking || state.Select != previous.Select)
                {
                    // 新接触和按下/抬起只建立基准，忽略按压导致的细小滑动。
                    touchOrigin = new InputPoint(state.X, state.Y);
                    dragging = false;
                }
                else
                {
                    float dx = state.X - touchOrigin.X;
                    float dy = state.Y - touchOrigin.Y;
                    if (!state.Select || dragging || dx * dx + dy * dy >= 0.035f * 0.035f)
                    {
                        dragging = state.Select;
                        MoveTo(Position.X + dx * height * 0.75f, Position.Y - dy * height * 0.75f);
                        // 到达边缘后继续滑动不积累位移，反向滑动立即响应。
                        touchOrigin = new InputPoint(state.X, state.Y);
                    }
                }
            }

            tracking = contact;
            if (!state.Analog)
            {
                // 快速点按可能在同一帧内按下、松开，也要留下一个小步进。
                float dx = state.X != previous.X ? state.X : 0;
                float dy = state.Y != previous.Y ? state.Y : 0;
                MoveTo(Position.X + dx * height * 0.015f, Position.Y - dy * height * 0.015f);
            }

            if (buttonsChanged)
            {
                Active = true;
            }

            previous = state;
            if (buttonsChanged)
            {
                QueueMouse();
            }

            if (menuChanged)
            {
                events.Enqueue(InputEvent.Keyboard(state.Menu ? new InputKeyboardState([KeyCode.Escape]) : InputKeyboardState.Empty));
            }
        }

        // 只有方向按钮的遥控器以及关闭触控时，按住方向持续移动。
        public void Advance(double elapsedSeconds)
        {
            if (!enabled || waitForRelease || previous.Analog)
            {
                return;
            }

            float seconds = (float)Math.Clamp(elapsedSeconds, 0, 0.05);
            MoveTo(Position.X + previous.X * height * 0.8f * seconds, Position.Y - previous.Y * height * 0.8f * seconds);
        }

        private void MoveTo(float x, float y)
        {
            if (!float.IsFinite(x) || !float.IsFinite(y))
            {
                return;
            }

            InputPoint position = new(Math.Clamp(x, 0, width - 1), Math.Clamp(y, 0, height - 1));
            if (position == Position)
            {
                return;
            }

            Position = position;
            Active = true;
            QueueMouse();
        }

        private void QueueMouse() => events.Enqueue(InputEvent.Mouse(MouseState));
    }
}
