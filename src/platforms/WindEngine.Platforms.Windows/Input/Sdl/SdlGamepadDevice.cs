using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using WindEngine;
    using System;
    using System.Threading;

    // SDL 3.4.16 的 joystick instance 生命周期；仅把游戏使用的状态投影到 InputGamePadState。
    // C# 改写，来源与许可见 Windows手柄输入.md 和 licenses/components/SDL-Input。
    internal abstract class SdlGamepadDevice : IWindowsHidGamepad, IWindowsHidRumble
    {
        internal WindowsHidVibration Vibration { get; } = new();
        private static int nextInstance;
        internal int InstanceId { get; private set; } = Interlocked.Increment(ref nextInstance);
        internal abstract string Key { get; }
        internal abstract string Name { get; }
        internal abstract string MappingKey { get; }
        internal InputGamePadState State { get; private set; }
        internal bool Removed { get; private set; }
        internal virtual bool Disconnected => Removed;
        internal virtual InputGamePadButtons? SupportedButtons => null;
        internal virtual GamepadAxes? SupportedAxes => null;
        public virtual bool SupportsRumble => false;
        public virtual int RumbleRefreshMilliseconds => 0;
        internal virtual int Priority => 1;

        internal void Update()
        {
            if (Removed)
            {
                return;
            }

            if (!ReadState(InstanceId, out InputGamePadState state))
            {
                Remove();
                return;
            }

            State = state;
        }

        internal void ResetInstance()
        {
            InstanceId = Interlocked.Increment(ref nextInstance);
            State = default;
        }

        internal void Remove()
        {
            Removed = true;
            State = default;
        }

        public abstract bool ReadState(int deviceId, out InputGamePadState state);
        public virtual bool SetRumble(ushort lowFrequency, ushort highFrequency) => false;
        public abstract void Dispose();
    }

    [System.Runtime.CompilerServices.InlineArray(InputGamePadFrame.Capacity)]
    internal struct SdlGamepadFrame
    {
        private SdlGamepadSnapshot first;
    }

    internal readonly record struct SdlGamepadSnapshot(InputGamePadState State, string MappingKey, string Name, bool SupportsRumble, InputGamePadButtons? Buttons = null, GamepadAxes? Axes = null);
}
