using System;

namespace WindEngine
{
    public sealed class InputController
    {
        private IInputSource inputSource;
        private InputGamePadState gamepadState;
        private bool gamepadVibrationEnabled;
        private int? vibratingDeviceId;
        private long vibrationEndTime;
        public bool SupportsGamepadVibration => this.inputSource?.SupportsGamepadVibration == true;
        public InputGamePadType GamepadType => this.gamepadState.DisplayType;

        public Vector2 TouchPos = new Vector2(0f, 0f);
        public void SetInputSource(IInputSource source)
        {
            StopGamepadVibration();
            this.inputSource = source ?? throw new ArgumentNullException(nameof(source));
            this.gamepadState = default;
            this.gamepadVibrationEnabled = false;
        }

        public void UpdateGamepadVibration(InputGamePadState state, bool enabled)
        {
            this.gamepadState = state;
            enabled &= !state.IsKeyboard;
            this.gamepadVibrationEnabled = enabled;
            if (this.vibratingDeviceId.HasValue && (!enabled || !state.IsConnected || this.vibratingDeviceId.Value != state.DeviceId || Environment.TickCount64 >= this.vibrationEndTime))
            {
                StopGamepadVibration();
            }
        }

        public void VibrateGamepad(TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero)
            {
                StopGamepadVibration();
                return;
            }

            if (!this.gamepadVibrationEnabled || !this.gamepadState.IsConnected || !SupportsGamepadVibration)
            {
                return;
            }

            int milliseconds = (int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000);
            long endTime = Environment.TickCount64 + milliseconds;
            // 跳过没有延长截止时间的重复事件，避免较短的效果截断正在播放的震动。
            if (this.vibratingDeviceId == this.gamepadState.DeviceId && endTime <= this.vibrationEndTime)
            {
                return;
            }

            this.vibratingDeviceId = this.gamepadState.DeviceId;
            this.vibrationEndTime = endTime;
            this.inputSource.SetGamepadVibration(this.gamepadState.DeviceId, TimeSpan.FromMilliseconds(milliseconds));
        }

        internal void ForgetReplacedVibration(int deviceId)
        {
            if (vibratingDeviceId == deviceId) vibratingDeviceId = null;
        }

        public void StopGamepadVibration()
        {
            if (this.vibratingDeviceId.HasValue)
            {
                int deviceId = this.vibratingDeviceId.Value;
                this.vibratingDeviceId = null;
                this.inputSource?.SetGamepadVibration(deviceId, TimeSpan.Zero);
            }
        }

        public void TestTouchCaps()
        {
            int? maximumTouchCount = this.inputSource?.MaximumTouchCount;
            if (maximumTouchCount.HasValue)
            {
                Debug.OutputDebug<string>($"maxPoints:{maximumTouchCount.Value}");
            }
        }

        public void HandleTouchInput()
        {
        }
    }
}
