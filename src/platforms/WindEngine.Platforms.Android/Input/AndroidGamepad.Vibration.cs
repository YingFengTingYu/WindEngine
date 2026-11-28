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
        private readonly Dictionary<int, long> pendingVibrations = new();
        private readonly Queue<int> vibrationDevices = new();
        private bool vibrationWorkerRunning;
        public void SetVibration(int deviceId, TimeSpan duration)
        {
            lock (sync)
            {
                if (devices.ContainsKey(deviceId))
                {
                    QueueVibration(deviceId, duration);
                }
            }
        }

        // 调用方持有 sync；这里只更新请求，不接触 Android 服务。
        private void QueueVibration(int deviceId, TimeSpan duration)
        {
            long endTime = duration <= TimeSpan.Zero ? 0 : Environment.TickCount64 + (long)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000);
            if (!pendingVibrations.ContainsKey(deviceId))
            {
                vibrationDevices.Enqueue(deviceId);
            }

            pendingVibrations[deviceId] = endTime;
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
                long endTime;
                lock (sync)
                {
                    if (!vibrationDevices.TryDequeue(out deviceId))
                    {
                        vibrationWorkerRunning = false;
                        return;
                    }

                    endTime = pendingVibrations[deviceId];
                    pendingVibrations.Remove(deviceId);
                }

                // 串行完成系统调用，停止指令不会被尚在执行的旧震动越过。
                try
                {
                    ApplyVibration(deviceId, endTime);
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

        private static void ApplyVibration(int deviceId, long endTime)
        {
            // 每次重新取得当前设备，不保存或释放与事件/轮询共用的 Java 包装对象。
            InputDevice device = InputDevice.GetDevice(deviceId);
            if (!IsGamepad(device))
            {
                return;
            }

            Vibrator vibrator;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                vibrator = device.VibratorManager?.DefaultVibrator;
            }
            else
            {
#pragma warning disable CA1422
                vibrator = device.Vibrator;
#pragma warning restore CA1422
            }

            if (vibrator?.HasVibrator != true)
            {
                return;
            }

            // 包括设备查询时间，排队期间已过期的效果只发送停止，不延后补播。
            long milliseconds = endTime == 0 ? 0 : Math.Clamp(endTime - Environment.TickCount64, 0, 5000);
            if (milliseconds == 0)
            {
                vibrator.Cancel();
            }
            else if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                using VibrationEffect effect = VibrationEffect.CreateOneShot(milliseconds, VibrationEffect.DefaultAmplitude);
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
