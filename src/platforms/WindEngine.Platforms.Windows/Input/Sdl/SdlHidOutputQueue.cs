namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // SDL_hidapi_rumble.c 的 C# 适配，固定来源和许可见 Windows手柄输入.md / SDL-Input。
    // 队列锁只管理请求；原生 I/O 使用设备锁，绝不持有队列锁等待设备。
    internal enum SdlHidOutputMerge
    {
        Report,
        Never,
        DualSense
    }

    internal sealed class SdlHidOutputQueue : IDisposable
    {
        private sealed record Request(SdlHidTransport Device, byte[] Data, SdlHidOutputMerge Merge, Action<bool> Completed);
        private readonly object gate = new();
        private readonly LinkedList<Request> requests = new();
        private readonly AutoResetEvent wake = new(false);
        private Thread worker;
        private bool stopping;
        internal bool Send(SdlHidTransport device, ReadOnlySpan<byte> data, SdlHidOutputMerge merge, Action<bool> completed)
        {
            if (data.Length is < 1 or > 128)
            {
                return false;
            }

            lock (this.gate)
            {
                if (this.stopping || device.Closing)
                {
                    return false;
                }

                // SDL 只比较本设备最后一份待发送报告，不能跨过启用/模式切换包合并。
                if (merge != SdlHidOutputMerge.Never && completed == null)
                {
                    for (LinkedListNode<Request> node = this.requests.Last; node != null; node = node.Previous)
                    {
                        Request previous = node.Value;
                        if (previous.Device != device)
                        {
                            continue;
                        }

                        if (previous.Completed == null && previous.Merge == merge && CanMerge(previous.Data, data, merge))
                        {
                            data.CopyTo(previous.Data);
                            return true;
                        }

                        break;
                    }
                }

                if (this.worker == null)
                {
                    this.worker = new Thread(Run)
                    {
                        IsBackground = true,
                        Name = "SDL HID output (C#)"
                    };
                    try
                    {
                        this.worker.Start();
                    }
                    catch
                    {
                        this.worker = null;
                        throw;
                    }
                }

                this.requests.AddLast(new Request(device, data.ToArray(), merge, completed));
                device.Pending++;
                this.wake.Set();
                return true;
            }
        }

        private static bool CanMerge(ReadOnlySpan<byte> previous, ReadOnlySpan<byte> next, SdlHidOutputMerge merge)
        {
            if (previous.Length != next.Length || previous[0] != next[0])
            {
                return false;
            }

            if (merge != SdlHidOutputMerge.DualSense)
            {
                return true;
            }

            int offset = next[0] == 0x31 ? 3 : 1;
            return next.Length >= offset + 2 && previous[offset] == next[offset] && previous[offset + 1] == next[offset + 1];
        }

        internal int Pending(SdlHidTransport device)
        {
            lock (this.gate)
            {
                return device.Pending;
            }
        }

        internal void Flush(SdlHidTransport device, bool close = false)
        {
            lock (this.gate)
            {
                if (close)
                {
                    device.Closing = true;
                }

                // 不能持有设备锁等待，否则输出线程无法完成；仅输入线程负责关闭原生句柄。
                while (device.Pending != 0)
                {
                    Monitor.Wait(this.gate);
                }
            }
        }

        private void Run()
        {
            using SdlWindowsDelay delay = new();
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.Highest;
            }
            catch (Exception)
            {
            }

            while (true)
            {
                Request request;
                lock (this.gate)
                {
                    if (this.stopping)
                    {
                        return;
                    }

                    request = this.requests.First?.Value;
                    if (request != null)
                    {
                        this.requests.RemoveFirst();
                    }
                }

                if (request == null)
                {
                    this.wake.WaitOne();
                    continue;
                }

                bool success = false;
                try
                {
                    success = request.Device.Write(request.Data);
                }
                catch (Exception)
                {
                }

                Complete(request, success);
                // 对齐 SDL：每份实际输出后让出 10 ms，避免连续震动饿死输入读取。
                delay.DelayMicroseconds(10000);
            }
        }

        private void Complete(Request request, bool success)
        {
            try
            {
                request.Completed?.Invoke(success);
            }
            catch (Exception)
            {
            }
            finally
            {
                lock (this.gate)
                {
                    request.Device.Pending--;
                    Monitor.PulseAll(this.gate);
                }
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                if (this.stopping)
                {
                    return;
                }

                this.stopping = true;
                this.wake.Set();
            }

            this.worker?.Join();
            // 已在执行的写入完成后，退出时剩余请求不再发往设备，但必须归还 pending 计数。
            while (true)
            {
                Request request;
                lock (this.gate)
                {
                    request = this.requests.First?.Value;
                    if (request == null)
                    {
                        break;
                    }

                    this.requests.RemoveFirst();
                }

                Complete(request, false);
            }

            this.wake.Dispose();
        }
    }

    // 一个物理接口一个设备锁。初始化、Feature 和 USB 命令仍按上游同步执行。
    // 输入更新用 TryEnter；输出繁忙时保留上次状态，继续更新其他设备。
    internal sealed class SdlHidTransport(IWindowsHidTransport transport, SdlHidOutputQueue output) : IWindowsHidTransport, IWindowsHidFeatureTransport, IWindowsUsbCommands
    {
        private readonly object io = new();
        private bool disposed;
        internal int Pending; // 由队列锁保护，包含正在写入的请求。
        internal bool Closing; // 由队列锁保护。
        public bool CanWrite => transport.CanWrite;
        public bool CanWriteFeature => transport is IWindowsHidFeatureTransport { CanWriteFeature: true };
        public int PendingOutput => output.Pending(this);

        public bool TryBeginUpdate() => Monitor.TryEnter(this.io);
        public void EndUpdate() => Monitor.Exit(this.io);
        public void FlushOutput() => output.Flush(this);
        public int Read(Span<byte> data, int timeout)
        {
            lock (this.io)
            {
                return this.disposed ? -1 : transport.Read(data, timeout);
            }
        }

        public bool Write(ReadOnlySpan<byte> data)
        {
            lock (this.io)
            {
                return !this.disposed && transport.Write(data);
            }
        }

        public bool WriteOutput(ReadOnlySpan<byte> data, SdlHidOutputMerge merge = SdlHidOutputMerge.Report, Action<bool> completed = null) => output.Send(this, data, merge, completed);
        public int GetFeature(Span<byte> data)
        {
            lock (this.io)
            {
                return !this.disposed && transport is IWindowsHidFeatureTransport feature ? feature.GetFeature(data) : -1;
            }
        }

        public bool SetFeature(Span<byte> data)
        {
            lock (this.io)
            {
                return !this.disposed && transport is IWindowsHidFeatureTransport feature && feature.SetFeature(data);
            }
        }

        public bool WriteCommand(ReadOnlySpan<byte> data)
        {
            lock (this.io)
            {
                return !this.disposed && transport is IWindowsUsbCommands commands && commands.WriteCommand(data);
            }
        }

        public int ReadReply(Span<byte> data, int timeout)
        {
            lock (this.io)
            {
                return !this.disposed && transport is IWindowsUsbCommands commands ? commands.ReadReply(data, timeout) : -1;
            }
        }

        public void Dispose()
        {
            output.Flush(this, close: true);
            lock (this.io)
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                // XP CancelIo 只取消发起线程的读取，因此句柄必须回到输入线程释放。
                transport.Dispose();
            }
        }
    }
}
