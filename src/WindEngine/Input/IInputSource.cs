using System;
using System.Collections.Generic;

namespace WindEngine
{
    public interface IInputSource
    {
        int? MaximumTouchCount { get; }

        /// <summary>
        /// Downward gravity in screen coordinates, in m/s². X points right, Y up, and Z out of
        /// the screen. Returns null when the sensor is disabled, unavailable, or has not reported.
        /// </summary>
        System.Numerics.Vector3? GetGravity() => null;

        InputGamePadState GetGamePadState();
        // 同一帧的两个独立设备；不支持多手柄的宿主保留单手柄能力。
        InputGamePadPair GetGamePadPair() => new(GetGamePadState(), default);
        InputGamePadFrame GetGamePads()
        {
            var pair = GetGamePadPair();
            InputGamePadFrame frame = default;
            frame[0] = pair.Primary;
            frame[1] = pair.Secondary;
            return frame;
        }
        // 后端具备震动输出能力即可返回 true，不依赖手柄是否已连接。
        bool SupportsGamepadVibration => false;

        // deviceId 与输入快照一致；零时长停止该手柄，正时长替换当前效果。
        void SetGamepadVibration(int deviceId, TimeSpan duration)
        {
        }

        GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) =>
            new(state.IsConnected, null, SupportsGamepadVibration && !state.IsKeyboard ? GamepadRumble.SingleChannel : GamepadRumble.None);

        bool SetGamepadVibration(int deviceId, float leftMotor, float rightMotor, TimeSpan duration)
        {
            if (!SupportsGamepadVibration) return false;
            SetGamepadVibration(deviceId, leftMotor == 0 && rightMotor == 0 ? TimeSpan.Zero : duration);
            return true;
        }

        InputKeyboardState GetKeyboardState();
        InputMouseState GetMouseState();
        // 支持时，键盘和指针只通过统一队列分发；快照仍供手柄模拟及静止触点使用。
        bool SupportsOrderedInput => false;

        bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            inputEvent = default;
            return false;
        }

        // 消息式后端保留帧间的鼠标边沿；轮询式后端继续使用当前状态。
        bool TryDequeueMouseState(out InputMouseState state)
        {
            state = default;
            return false;
        }

        IReadOnlyList<InputTouch> GetTouchState();
        void SetTouchDisplaySize(int width, int height);
    }

    /// <summary>Four physical controllers sampled together. A disconnected slot contains the default state.</summary>
    [System.Runtime.CompilerServices.InlineArray(Capacity)]
    public struct InputGamePadFrame
    {
        public const int Capacity = 4;
        private InputGamePadState first;

        public readonly InputGamePadPair Pair => new(this[0], this[1]);

        internal static InputGamePadFrame AssignSlots(in InputGamePadFrame previous, in InputGamePadFrame incoming)
        {
            InputGamePadFrame result = default;
            int used = 0;
            for (int slot = 0; slot < Capacity; slot++)
            {
                if (!previous[slot].IsConnected) continue;
                for (int index = 0; index < Capacity; index++)
                {
                    if (incoming[index].IsConnected && incoming[index].DeviceId == previous[slot].DeviceId)
                    {
                        result[slot] = incoming[index];
                        used |= 1 << index;
                        break;
                    }
                }
            }
            int free = 0;
            for (int index = 0; index < Capacity; index++)
            {
                if (!incoming[index].IsConnected || (used & (1 << index)) != 0) continue;
                bool alreadyAssigned = false;
                for (int slot = 0; slot < Capacity; slot++)
                    if (result[slot].IsConnected && result[slot].DeviceId == incoming[index].DeviceId) alreadyAssigned = true;
                if (alreadyAssigned) continue;
                while (result[free].IsConnected) free++;
                result[free] = incoming[index];
            }
            return result;
        }
    }

    public readonly record struct InputGamePadPair(InputGamePadState Primary, InputGamePadState Secondary)
    {
        // 由共享核心添加的本地双人键盘来源，不占用平台的两个实体手柄槽位。
        internal InputGamePadState Keyboard { get; init; }
    }

    public readonly record struct InputPoint(float X, float Y)
    {
        public InputPoint(System.Numerics.Vector2 position) : this(position.X, position.Y) { }
    }
    public enum InputButtonState
    {
        Released,
        Pressed
    }

    public readonly record struct InputMouseState(InputPoint Position, InputButtonState LeftButton, InputButtonState RightButton, int ScrollWheelValue)
    {
        public const int WheelDeltaPerStep = 120;
        public InputButtonState MiddleButton { get; init; }
        /// <summary>Cumulative horizontal wheel travel. Positive values scroll to the right.</summary>
        public int HorizontalScrollWheelValue { get; init; }
        public InputButtonState XButton1 { get; init; }
        public InputButtonState XButton2 { get; init; }
        public bool AnyButtonPressed => LeftButton == InputButtonState.Pressed || RightButton == InputButtonState.Pressed || MiddleButton == InputButtonState.Pressed || XButton1 == InputButtonState.Pressed || XButton2 == InputButtonState.Pressed;
    }

    // 顺序与游戏的六套手柄素材一致；未归类的设备使用 Xbox。
    public enum InputGamePadType
    {
        Xbox,
        Steam,
        PlayStation,
        Switch,
        JoyConLeft,
        JoyConRight
    }

    public readonly record struct InputGamePadState(InputButtonState BackButton)
    {
        public InputGamePadState(int deviceId, InputGamePadButtons buttons, InputPoint leftStick, float leftTrigger = 0f, float rightTrigger = 0f, InputPoint rightStick = default) : this((buttons & InputGamePadButtons.Back) != 0 ? InputButtonState.Pressed : InputButtonState.Released)
        {
            IsConnected = true;
            DeviceId = deviceId;
            Buttons = buttons;
            LeftStick = leftStick;
            LeftTrigger = leftTrigger;
            RightTrigger = rightTrigger;
            RightStick = rightStick;
        }

        public bool IsConnected { get; init; }
        public int DeviceId { get; init; }
        public bool IsKeyboard { get; init; }
        public InputGamePadType Type { get; init; }
        public InputGamePadType DisplayType => IsConnected && Type is >= InputGamePadType.Xbox and <= InputGamePadType.JoyConRight ? Type : InputGamePadType.Xbox;
        public InputGamePadButtons Buttons { get; init; }
        // 摇杆范围 [-1, 1]，X 向右、Y 向上；扳机范围 [0, 1]。
        public InputPoint LeftStick { get; init; }
        public InputPoint RightStick { get; init; }
        public float LeftTrigger { get; init; }
        public float RightTrigger { get; init; }
    }

    [Flags]
    public enum InputGamePadButtons
    {
        None = 0,
        DPadUp = 0x0001,
        DPadDown = 0x0002,
        DPadLeft = 0x0004,
        DPadRight = 0x0008,
        Start = 0x0010,
        Back = 0x0020,
        LeftStick = 0x0040,
        RightStick = 0x0080,
        LeftShoulder = 0x0100,
        RightShoulder = 0x0200,
        A = 0x1000,
        B = 0x2000,
        X = 0x4000,
        Y = 0x8000
    }

    public enum InputTouchState
    {
        Pressed,
        Moved,
        Released,
        Invalid,
        CanceledAll
    }

    public readonly record struct InputTouch(int Id, InputPoint Position, InputPoint PreviousPosition, bool HasPreviousPosition, InputTouchState State);
    public sealed class InputKeyboardState
    {
        public static InputKeyboardState Empty { get; } = new(Array.Empty<KeyCode>());

        private readonly HashSet<KeyCode> pressedKeys;
        public InputKeyboardState(IEnumerable<KeyCode> pressedKeys)
        {
            this.pressedKeys = new HashSet<KeyCode>(pressedKeys);
        }

        public IReadOnlyCollection<KeyCode> PressedKeys => this.pressedKeys;

        public bool IsKeyUp(KeyCode key)
        {
            return !this.pressedKeys.Contains(key);
        }
    }
}
