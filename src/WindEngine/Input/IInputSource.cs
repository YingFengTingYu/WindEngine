using System;
using System.Collections.Generic;

namespace WindEngine.Input
{
    // A host can honor a system-wide confirm button without remapping gameplay input.
    internal interface IUiGamepadMapping
    {
        InputGamePadState ForNavigation(InputGamePadState state);
    }

    public interface IInputSource
    {
        int? MaximumTouchCount { get; }

        /// <summary>
        /// Downward gravity in screen coordinates, in m/s². X points right, Y up, and Z out of
        /// the screen. Returns null when the sensor is disabled, unavailable, or has not reported.
        /// </summary>
        System.Numerics.Vector3? GetGravity() => null;

        /// <summary>One sample per device. Enumeration order is not a request to switch players.</summary>
        InputGamePadFrame GetGamePads() => default;

        /// <summary>Explicit host selection within the last sample. Null keeps the current controller.</summary>
        int? ActiveGamepadId => null;

        bool SupportsGamepadVibration => false;
        float DefaultVibrationStrength => 0.5f;
        GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) =>
            new(state.IsConnected, null, SupportsGamepadVibration && !state.IsKeyboard ? GamepadRumble.SingleChannel : GamepadRumble.None);

        /// <summary>Replace this device's effect. Zero duration stops both motors.</summary>
        bool SetGamepadVibration(int deviceId, float leftMotor, float rightMotor, TimeSpan duration) => false;

        /// <summary>Discard queued edges and deferred text without delivering them. Called on the application thread.</summary>
        void DiscardPendingInput()
        {
            if (SupportsOrderedInput)
                while (TryDequeueInputEvent(out _)) { }
            else
                while (TryDequeueMouseState(out _)) { }
        }

        InputKeyboardState GetKeyboardState();
        InputMouseState GetMouseState();
        // 支持时，键盘和指针只通过统一队列分发；快照不重复派发。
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
    }
}
