using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;

    internal interface IWindowsHidGamepad : IDisposable
    {
        bool ReadState(int deviceId, out InputGamePadState state);
    }

    // 输入线程拥有传输句柄并发布快照；异步输出与输入更新共享设备锁。
    internal abstract class WindowsHidGamepad : IWindowsHidGamepad, IWindowsHidLayout
    {
        protected readonly IWindowsHidTransport Transport;
        private readonly byte[] input = new byte[4096];
        private InputGamePadState lastState;
        private long lastInput;
        protected long InputAge => Environment.TickCount64 - this.lastInput;
        internal SdlSonyConnection SonyConnection { get; set; }
        internal SdlHidConnection Connection { get; set; }
        internal virtual string ConnectionFamily => GetType().Name;
        internal virtual string ProtocolSerial => null;
        internal virtual bool IsReceiver => false;

        private bool prepared;
        private bool logicallyConnected;
        internal string SourcePath { get; set; }
        internal bool HasConnectedInput => this.logicallyConnected;
        public int LayoutRevision { get; protected set; }
        internal abstract string Name { get; }
        protected virtual bool ReportsOnlyChanges => false;
        protected virtual bool KeepTransportWhileIdle => ReportsOnlyChanges;

        protected virtual bool PrepareDevice() => true;
        protected virtual bool UpdateTransport() => true;
        protected virtual int ReadInput(Span<byte> data, int timeout) => this.Transport.Read(data, timeout);
        protected virtual void BeginUpdate()
        {
        }

        internal abstract bool TryDecode(ReadOnlySpan<byte> report, int id, out InputGamePadState state);
        protected WindowsHidGamepad(IWindowsHidTransport transport)
        {
            this.Transport = transport;
        }

        internal bool Initialize()
        {
            // SDL 打开已识别的接口不要求先收到按键包；简单模式可能空闲时完全不发包。
            // 输入由随后非阻塞的 Update 消费，避免把空闲手柄误判成初始化失败。
            return Prepare();
        }

        internal bool Prepare()
        {
            if (!this.prepared)
            {
                this.prepared = PrepareDevice();
            }

            return this.prepared;
        }

        private void RefreshConnection()
        {
            if (Connection == null)
            {
                return;
            }

            string serial = ProtocolSerial == null ? Connection.Serial : SdlHidConnection.NormalizeSerial(ProtocolSerial);
            if (serial != Connection.Serial || IsReceiver != Connection.Receiver)
            {
                Connection = Connection with
                {
                    Serial = serial,
                    Receiver = IsReceiver
                };
                this.lastState = default;
                LayoutRevision++;
            }
        }

        public bool ReadState(int deviceId, out InputGamePadState state)
        {
            if (!this.Transport.TryBeginUpdate())
            {
                state = this.lastState with
                {
                    DeviceId = deviceId
                };
                return true;
            }

            try
            {
                return ReadStateLocked(deviceId, out state);
            }
            finally
            {
                this.Transport.EndUpdate();
            }
        }

        private bool ReadStateLocked(int deviceId, out InputGamePadState state)
        {
            BeginUpdate();
            if (!UpdateTransport())
            {
                state = default;
                return false;
            }

            for (int i = 0; i < 64; i++)
            {
                int count = ReadInput(this.input, 0);
                if (count < 0)
                {
                    state = default;
                    return false;
                }

                if (count == 0)
                {
                    break;
                }

                if (TryDecode(this.input.AsSpan(0, count), deviceId, out InputGamePadState next))
                {
                    this.lastState = next;
                    this.lastInput = Environment.TickCount64;
                }

                RefreshConnection();
            }

            RefreshConnection();
            long age = Environment.TickCount64 - this.lastInput;
            state = ReportsOnlyChanges || age < 500 ? this.lastState with
            {
                DeviceId = deviceId
            }

            : default;
            if (this.logicallyConnected != state.IsConnected)
            {
                this.logicallyConnected = state.IsConnected;
                LayoutRevision++;
            }

            return KeepTransportWhileIdle || age < 2000;
        }

        public virtual void Dispose() => this.Transport.Dispose();
    }
}
