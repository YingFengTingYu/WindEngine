using System;
using System.Threading;

namespace WindEngine
{
    // 用于只有马达开关、没有时长参数的后端。停止不依赖游戏帧率或加载进度。
    public sealed class GamepadVibrationTimer : IDisposable
    {
        private readonly object gate = new();
        private readonly Func<int, float, float, bool> setMotors;
        private Timer timer;
        private int? deviceId;
        private long endTime;
        public GamepadVibrationTimer(Action<int, bool> setMotors)
        {
            ArgumentNullException.ThrowIfNull(setMotors);
            this.setMotors = (id, low, high) => { setMotors(id, low > 0 || high > 0); return true; };
        }

        public GamepadVibrationTimer(Func<int, float, float, bool> setMotors) =>
            this.setMotors = setMotors ?? throw new ArgumentNullException(nameof(setMotors));

        public void SetVibration(int targetDeviceId, TimeSpan duration) => SetVibration(targetDeviceId, 0.5f, 0.5f, duration);

        public bool SetVibration(int targetDeviceId, float low, float high, TimeSpan duration)
        {
            lock (this.gate)
            {
                if (duration <= TimeSpan.Zero || (low == 0 && high == 0))
                {
                    if (this.deviceId == targetDeviceId)
                    {
                        Stop();
                    }

                    return true;
                }

                if (this.deviceId.HasValue && this.deviceId.Value != targetDeviceId)
                {
                    Stop();
                }

                int milliseconds = (int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000);
                this.deviceId = targetDeviceId;
                this.endTime = Environment.TickCount64 + milliseconds;
                if (!this.setMotors(targetDeviceId, low, high))
                {
                    Stop();
                    return false;
                }
                this.timer ??= new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
                this.timer.Change(milliseconds, Timeout.Infinite);
                return true;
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
                this.setMotors(stoppedDeviceId, 0, 0);
            }
        }
    }
}
