namespace WindEngine.Platforms.Windows
{
    using System;

    internal interface IWindowsHidRumble
    {
        bool SupportsRumble { get; }

        int RumbleRefreshMilliseconds => 0;

        bool SetRumble(ushort lowFrequency, ushort highFrequency);
    }

    // 请求跨线程传递；Update/Detach 在输入线程执行，普通 HID 报告交给输出队列。
    internal sealed class WindowsHidVibration
    {
        private readonly object gate = new();
        private int requestedId = -1;
        private long deadline;
        private IWindowsHidGamepad owner;
        private int ownerId;
        private long nextRefresh;
        internal bool IsRunning { get; private set; }

        internal void Request(int id, TimeSpan duration, long now)
        {
            lock (this.gate)
            {
                if (duration <= TimeSpan.Zero)
                {
                    if (this.requestedId == id)
                    {
                        this.deadline = 0;
                    }

                    return;
                }

                this.requestedId = id;
                this.deadline = now + (long)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000);
            }
        }

        internal bool Cancel()
        {
            lock (this.gate)
            {
                bool changed = this.deadline != 0;
                this.deadline = 0;
                return changed;
            }
        }

        internal void Update(IWindowsHidGamepad target, int id, bool activeAndConnected, long now)
        {
            if (!ReferenceEquals(this.owner, target) || this.ownerId != id)
            {
                if (this.owner != null)
                {
                    Cancel();
                }

                StopOutput();
                this.owner = target;
                this.ownerId = id;
            }

            if (!activeAndConnected)
            {
                Cancel();
            }

            bool wanted;
            lock (this.gate)
            {
                wanted = activeAndConnected && this.requestedId == id && now < this.deadline;
            }

            if (this.owner is not IWindowsHidRumble rumble || !rumble.SupportsRumble)
            {
                wanted = false;
            }

            if (!wanted)
            {
                StopOutput();
                return;
            }

            IWindowsHidRumble output = (IWindowsHidRumble)this.owner;
            if (!IsRunning || (output.RumbleRefreshMilliseconds > 0 && now >= this.nextRefresh))
            {
                // 写入失败也可能已发送部分数据，因此仍尝试发停止包，不让输出错误关闭输入。
                IsRunning = true;
                long started = Environment.TickCount64;
                if (!Send(output, 32767, 32767))
                {
                    Cancel();
                    StopOutput();
                    return;
                }

                long completed = now + Environment.TickCount64 - started;
                lock (this.gate)
                {
                    wanted = this.requestedId == id && completed < this.deadline;
                }

                if (!wanted)
                {
                    StopOutput();
                    return;
                }

                this.nextRefresh = completed + output.RumbleRefreshMilliseconds;
            }
        }

        internal void Detach()
        {
            Cancel();
            StopOutput();
            this.owner = null;
        }

        private void StopOutput()
        {
            if (!IsRunning)
            {
                return;
            }

            IsRunning = false;
            if (this.owner is IWindowsHidRumble rumble)
            {
                _ = Send(rumble, 0, 0);
            }
        }

        private static bool Send(IWindowsHidRumble output, ushort low, ushort high)
        {
            try
            {
                return output.SetRumble(low, high);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
