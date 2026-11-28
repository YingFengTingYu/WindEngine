using System;
using System.Threading;

namespace WindEngine
{
    // 用于只有马达开关、没有时长参数的后端。停止不依赖游戏帧率或加载进度。
    public sealed class GamepadVibrationTimer : IDisposable
    {
        private readonly object gate = new();
        private readonly Action<int, bool> setMotors;
        private Timer timer;
        private int? deviceId;
        private long endTime;
        public GamepadVibrationTimer(Action<int, bool> setMotors)
        {
            this.setMotors = setMotors ?? throw new ArgumentNullException(nameof(setMotors));
        }

        public void SetVibration(int targetDeviceId, TimeSpan duration)
        {
            lock (this.gate)
            {
                if (duration <= TimeSpan.Zero)
                {
                    if (this.deviceId == targetDeviceId)
                    {
                        Stop();
                    }

                    return;
                }

                if (this.deviceId.HasValue && this.deviceId.Value != targetDeviceId)
                {
                    Stop();
                }

                int milliseconds = (int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000);
                this.deviceId = targetDeviceId;
                this.endTime = Environment.TickCount64 + milliseconds;
                this.setMotors(targetDeviceId, true);
                this.timer ??= new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
                this.timer.Change(milliseconds, Timeout.Infinite);
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                Stop();
            }
        }

        private void OnTimer(object state)
        {
            lock (this.gate)
            {
                if (!this.deviceId.HasValue)
                {
                    return;
                }

                // Change/Dispose 前已排队的回调不能提前停止后来的效果。
                long remaining = this.endTime - Environment.TickCount64;
                if (remaining > 0)
                {
                    this.timer.Change((int)remaining, Timeout.Infinite);
                    return;
                }

                Stop();
            }
        }

        private void Stop()
        {
            this.timer?.Dispose();
            this.timer = null;
            if (this.deviceId.HasValue)
            {
                int stoppedDeviceId = this.deviceId.Value;
                this.deviceId = null;
                this.setMotors(stoppedDeviceId, false);
            }
        }
    }
}
