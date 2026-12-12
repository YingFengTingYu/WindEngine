using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;

    // 只负责加载/焦点门控、用户映射和设置入口；设备实现由 SDL C# 后端提供。
    internal sealed class Win32Gamepad : IDisposable
    {
        private readonly SdlWindowsDiscovery discovery;
        private readonly WindowsGamepadMappings mappings;
        private SdlWindowsGamepad backend;
        private nint window;
        private bool ready;
        private bool active = true;
        private bool disposed;
        private int mappingRevision = -1;
        private bool mappingNeedsNeutral;
        public Win32Gamepad(string settingsPath)
        {
            this.discovery = new();
            this.mappings = new WindowsGamepadMappings(settingsPath);
        }

        public void Initialize(nint window)
        {
            if (this.disposed || this.window != 0)
            {
                return;
            }

            this.window = window;
            this.discovery?.Initialize(window);
        }

        internal void OnDeviceChange(nint reason, nint data) => this.discovery?.OnDeviceChange(reason, data);
        public void SetReady(bool value)
        {
            if (this.disposed || this.ready == value)
            {
                return;
            }

            this.ready = value;
            this.backend?.SetActive(this.active && this.ready);
        }

        public void SetActive(bool value)
        {
            if (this.disposed)
            {
                return;
            }

            this.active = value;
            this.backend?.SetActive(value && this.ready);
        }

        public bool SupportsVibration => !this.disposed && this.ready && this.active && this.backend?.SupportsVibration == true;

        public bool SetVibration(int id, float low, float high, TimeSpan duration) =>
            !disposed && (duration <= TimeSpan.Zero || ready && active && !mappingNeedsNeutral) &&
            backend?.SetVibration(id, low, high, duration) == true;

        public GamepadCapabilities GetCapabilities(InputGamePadState state)
        {
            var devices = backend?.GetSnapshots() ?? default;
            for (int i = 0; i < InputGamePadFrame.Capacity; i++)
            {
                var entry = devices[i];
                if (entry.State.IsConnected && entry.State.DeviceId == state.DeviceId)
                    return new(true, entry.Name, entry.SupportsRumble ? GamepadRumble.DualMotor : GamepadRumble.None, entry.Buttons, entry.Axes);
            }
            return default;
        }

        public InputGamePadFrame GetGamePads()
        {
            if (!this.ready || !this.active || this.disposed || this.window == 0)
            {
                return default;
            }

            this.backend ??= new SdlWindowsGamepad(window, discovery);
            SdlGamepadFrame devices = this.backend.GetSnapshots();
            if (this.mappingRevision != this.mappings.Revision)
            {
                bool changed = this.mappingRevision >= 0;
                this.mappingRevision = this.mappings.Revision;
                this.mappingNeedsNeutral = changed;
                if (changed)
                {
                    this.backend.StopVibration();
                    return default;
                }
            }

            if (this.mappingNeedsNeutral)
            {
                for (int i = 0; i < InputGamePadFrame.Capacity; i++)
                {
                    if (!IsNeutral(devices[i].State)) return default;
                }

                this.mappingNeedsNeutral = false;
            }

            InputGamePadFrame frame = default;
            for (int i = 0; i < InputGamePadFrame.Capacity; i++)
                if (devices[i].State.IsConnected) frame[i] = this.mappings.Apply(devices[i].MappingKey ?? "*", devices[i].State);
            return frame;
        }

        private static bool IsNeutral(InputGamePadState state) => !state.IsConnected || state.Buttons == 0 && MathF.Abs(state.LeftStick.X) <= 0.2f && MathF.Abs(state.LeftStick.Y) <= 0.2f && MathF.Abs(state.RightStick.X) <= 0.2f && MathF.Abs(state.RightStick.Y) <= 0.2f && state.LeftTrigger <= 0.1f && state.RightTrigger <= 0.1f;
        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.discovery?.Dispose();
            this.backend?.Dispose();
        }
    }
}
