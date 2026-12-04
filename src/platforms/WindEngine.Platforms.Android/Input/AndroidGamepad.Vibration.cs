using global::Android.Views;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vibrator = global::Android.OS.Vibrator;
using VibrationEffect = global::Android.OS.VibrationEffect;

namespace WindEngine.Platforms.Android
{
    internal sealed partial class AndroidGamepad
    {
        private readonly Dictionary<int, (long End, float Strength)> pendingVibrations = new();
        private readonly Queue<int> vibrationDevices = new();
        private bool vibrationWorkerRunning;
        public void SetVibration(int deviceId, TimeSpan duration) => SetVibration(deviceId, 0.5f, 0.5f, duration);
        public bool SetVibration(int deviceId, float low, float high, TimeSpan duration)
        {
            lock (sync)
            {
                if (devices.ContainsKey(deviceId))
                {
                    QueueVibration(deviceId, duration, Math.Max(low, high));
                    return true;
                }
                return false;
            }
        }

        // 调用方持有 sync；这里只更新请求，不接触 Android 服务。
        private void QueueVibration(int deviceId, TimeSpan duration, float strength = 0.5f)
        {
            long endTime = duration <= TimeSpan.Zero ? 0 : Environment.TickCount64 + (long)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000);
            if (!pendingVibrations.ContainsKey(deviceId))
            {
                vibrationDevices.Enqueue(deviceId);
            }

            pendingVibrations[deviceId] = (endTime, strength);
            if (!vibrationWorkerRunning)
            {
                vibrationWorkerRunning = true;
                _ = Task.Run(ProcessVibrations);
            }
        }

        private void ProcessVibrations()
        {
            while (true)
            {
                int deviceId;
                (long End, float Strength) request;
                lock (sync)
                {
                    if (!vibrationDevices.TryDequeue(out deviceId))
                    {
                        vibrationWorkerRunning = false;
                        return;
                    }

                    request = pendingVibrations[deviceId];
                    pendingVibrations.Remove(deviceId);
                }

                // 串行完成系统调用，停止指令不会被尚在执行的旧震动越过。
                try
                {
                    ApplyVibration(deviceId, request.End, request.Strength);
                }
                catch (Exception ex)
                {
                    // 断连或系统服务异常不能中断后续停止指令，也不能让后台任务永久失效。
                    try
                    {
                        System.Diagnostics.Trace.TraceWarning($"Gamepad vibration failed: {ex.Message}");
                    }
                    catch
                    {
                    }
                }
            }
        }

        internal static GamepadCapabilities Describe(InputGamePadState pad)
        {
            var device = InputDevice.GetDevice(pad.DeviceId);
            if (!IsGamepad(device)) return default;
            GamepadAxes axes = 0;
            if (device.GetMotionRange(Axis.X) != null) axes |= GamepadAxes.LeftStick;
            if (device.GetMotionRange(Axis.Z) != null || device.GetMotionRange(Axis.Rx) != null) axes |= GamepadAxes.RightStick;
            if (device.GetMotionRange(Axis.Ltrigger) != null || device.GetMotionRange(Axis.Brake) != null) axes |= GamepadAxes.LeftTrigger;
            if (device.GetMotionRange(Axis.Rtrigger) != null || device.GetMotionRange(Axis.Gas) != null) axes |= GamepadAxes.RightTrigger;
            var keys = device.HasKeys((int)Keycode.ButtonA, (int)Keycode.ButtonB, (int)Keycode.ButtonX, (int)Keycode.ButtonY,
                (int)Keycode.ButtonStart, (int)Keycode.ButtonSelect, (int)Keycode.ButtonL1, (int)Keycode.ButtonR1,
                (int)Keycode.ButtonThumbl, (int)Keycode.ButtonThumbr, (int)Keycode.DpadUp, (int)Keycode.DpadDown,
                (int)Keycode.DpadLeft, (int)Keycode.DpadRight);
            ReadOnlySpan<InputGamePadButtons> flags = [InputGamePadButtons.A, InputGamePadButtons.B, InputGamePadButtons.X, InputGamePadButtons.Y,
                InputGamePadButtons.Start, InputGamePadButtons.Back, InputGamePadButtons.LeftShoulder, InputGamePadButtons.RightShoulder,
                InputGamePadButtons.LeftStick, InputGamePadButtons.RightStick, InputGamePadButtons.DPadUp, InputGamePadButtons.DPadDown,
                InputGamePadButtons.DPadLeft, InputGamePadButtons.DPadRight];
            InputGamePadButtons buttons = 0;
            for (int i = 0; i < flags.Length; i++) if (keys[i]) buttons |= flags[i];
            if (device.GetMotionRange(Axis.HatX) != null) buttons |= InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadRight;
            if (device.GetMotionRange(Axis.HatY) != null) buttons |= InputGamePadButtons.DPadUp | InputGamePadButtons.DPadDown;
            if (pad.Type is InputGamePadType.JoyConLeft or InputGamePadType.JoyConRight)
                return new(true, device.Name, GetVibrator(device)?.HasVibrator == true ? GamepadRumble.SingleChannel : GamepadRumble.None);
            buttons = GamepadButtonMapping.FromPositions(buttons, GamepadButtonMapping.IsNintendoLayout(device.Name, device.VendorId, device.ProductId));
            return new(true, device.Name, GetVibrator(device)?.HasVibrator == true ? GamepadRumble.SingleChannel : GamepadRumble.None, buttons, axes);
        }

        private static Vibrator GetVibrator(InputDevice device)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(31)) return device.VibratorManager?.DefaultVibrator;
#pragma warning disable CA1422
            return device.Vibrator;
#pragma warning restore CA1422
        }

        private static void ApplyVibration(int deviceId, long endTime, float strength)
        {
            // 每次重新取得当前设备，不保存或释放与事件/轮询共用的 Java 包装对象。
            InputDevice device = InputDevice.GetDevice(deviceId);
            if (!IsGamepad(device))
            {
                return;
            }

            Vibrator vibrator = GetVibrator(device);
            if (vibrator?.HasVibrator != true)
            {
                return;
            }

            // 包括设备查询时间，排队期间已过期的效果只发送停止，不延后补播。
            long milliseconds = endTime == 0 ? 0 : Math.Clamp(endTime - Environment.TickCount64, 0, 5000);
            if (milliseconds == 0 || strength <= 0)
            {
                vibrator.Cancel();
            }
            else if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                using VibrationEffect effect = VibrationEffect.CreateOneShot(milliseconds, Math.Clamp((int)Math.Round(strength * 255), 1, 255));
                vibrator.Vibrate(effect);
            }
            else
            {
#pragma warning disable CA1422
                vibrator.Vibrate(milliseconds);
#pragma warning restore CA1422
            }
        }
    }
}
