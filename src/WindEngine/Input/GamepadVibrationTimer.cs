#nullable enable annotations
using System;
using System.Threading;

namespace WindEngine.Input
{
    // 用于只有马达开关、没有时长参数的后端。停止不依赖游戏帧率或加载进度。
    public sealed class GamepadVibrationTimer : IDisposable
    {
        private readonly object gate = new();
        private readonly Func<int, float, float, bool> setMotors;
        private readonly TimeProvider clock;
        private ITimer timer;
        private bool disposed;
        private int? deviceId;
        private long started;
        private TimeSpan length;

        public GamepadVibrationTimer(Func<int, float, float, bool> setMotors, TimeProvider? clock = null)
        {
            this.setMotors = setMotors ?? throw new ArgumentNullException(nameof(setMotors));
            this.clock = clock ?? TimeProvider.System;
        }

        public void SetVibration(int targetDeviceId, TimeSpan duration) => SetVibration(targetDeviceId, 0.5f, 0.5f, duration);

        public bool SetVibration(int targetDeviceId, float low, float high, TimeSpan duration)
        {
            lock (this.gate)
            {
                if (disposed) return false;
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
                started = clock.GetTimestamp();
                length = TimeSpan.FromMilliseconds(milliseconds);
                if (!this.setMotors(targetDeviceId, low, high))
                {
                    Stop();
                    return false;
                }
                this.timer ??= clock.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                this.timer.Change(length, Timeout.InfiniteTimeSpan);
                return true;
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                disposed = true;
                Stop();
            }
        }

        private void OnTimer(object? state)
        {
            lock (this.gate)
            {
                if (!this.deviceId.HasValue)
                {
                    return;
                }

                // Change/Dispose 前已排队的回调不能提前停止后来的效果。
                var remaining = length - clock.GetElapsedTime(started);
                if (remaining > TimeSpan.Zero)
                {
                    this.timer.Change(TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds)), Timeout.InfiniteTimeSpan);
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
