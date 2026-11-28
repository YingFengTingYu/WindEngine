using System.Buffers;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch
{
    internal sealed class SwitchTlsStream : Stream
    {
        private const uint WouldBlock = (204u << 9) | 123u;
        private readonly object gate = new();
        private readonly TlsConnection connection;
        private readonly CancellationTokenSource closed = new();
        private readonly CancellationToken closedToken;
        private readonly SemaphoreSlim reader = new(1, 1);
        private readonly SemaphoreSlim writer = new(1, 1);
        private bool disposed;

        private SwitchTlsStream(TlsConnection connection)
        {
            this.connection = connection;
            closedToken = closed.Token;
        }

        internal static async ValueTask<Stream> ConnectAsync(Socket socket, string host, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            TlsConnection connection = new(socket, host);
            SwitchTlsStream stream = new(connection);
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    uint result = Handshake(connection.DangerousGetHandle());
                    GC.KeepAlive(connection);
                    if (result != WouldBlock) { Check(result, "handshake"); return stream; }
                    await Task.Delay(10, token).ConfigureAwait(false);
                }
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public override bool CanRead => !connection.IsClosed;
        public override bool CanWrite => !connection.IsClosed;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => ObjectDisposedException.ThrowIf(connection.IsClosed, this);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override void Write(byte[] buffer, int offset, int count)
            => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, closedToken);
            CancellationToken token = linked.Token;
            await reader.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                if (buffer.IsEmpty) { return 0; }
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    uint result = TryRead(buffer, out uint count);
                    if (result != WouldBlock)
                    {
                        Check(result, "read");
                        if (count > buffer.Length) { throw new IOException("TLS read returned an invalid length."); }
                        return checked((int)count);
                    }
                    await Task.Delay(10, token).ConfigureAwait(false);
                }
            }
            finally { reader.Release(); }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, closedToken);
            CancellationToken token = linked.Token;
            await writer.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(connection.IsClosed, this);
                while (!buffer.IsEmpty)
                {
                    token.ThrowIfCancellationRequested();
                    uint result = TryWrite(buffer, out uint count);
                    if (result == WouldBlock) { await Task.Delay(10, token).ConfigureAwait(false); continue; }
                    Check(result, "write");
                    if (count == 0 || count > buffer.Length) { throw new IOException("TLS write made no valid progress."); }
                    buffer = buffer[(int)count..];
                }
            }
            finally { writer.Release(); }
        }

        private unsafe uint TryRead(Memory<byte> buffer, out uint count)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                using MemoryHandle pinned = buffer.Pin();
                uint result = NativeRead(connection.DangerousGetHandle(), pinned.Pointer, (uint)buffer.Length, out count);
                GC.KeepAlive(connection);
                return result;
            }
        }

        private unsafe uint TryWrite(ReadOnlyMemory<byte> buffer, out uint count)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                using MemoryHandle pinned = buffer.Pin();
                uint result = NativeWrite(connection.DangerousGetHandle(), pinned.Pointer, (uint)buffer.Length, out count);
                GC.KeepAlive(connection);
                return result;
            }
        }

        protected override void Dispose(bool disposing)
        {
            bool first;
            lock (gate)
            {
                first = !disposed;
                disposed = true;
                connection.Dispose();
            }
            // Cancellation may synchronously run continuations that re-enter this stream.
            // Never run those callbacks under the native connection gate.
            if (first && disposing)
            {
                try { closed.Cancel(); }
                finally { closed.Dispose(); }
            }
            base.Dispose(disposing);
        }

        // Own both resources together: close libnx SSL before releasing the Socket descriptor.
        // SafeHandle also closes them when a caller abandons a response.
        private sealed class TlsConnection : SafeHandle
        {
            private readonly Socket socket;

            internal TlsConnection(Socket socket, string host) : base(0, ownsHandle: true)
            {
                this.socket = socket;
                Check(Open(checked((int)socket.Handle), host, out nint value), "initialize");
                SetHandle(value);
            }

            public override bool IsInvalid => handle == 0;

            protected override bool ReleaseHandle()
            {
                try { SwitchTlsStream.Close(handle); }
                finally { socket.Dispose(); }
                return true;
            }
        }

        private static void Check(uint result, string operation)
        {
            if (result != 0) { throw new IOException($"libnx TLS {operation} failed: 0x{result:X8}."); }
        }

        [DllImport("__Internal", EntryPoint = "wind_nx_tls_open")]
        private static extern uint Open(int fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string hostname, out nint connection);
        [DllImport("__Internal", EntryPoint = "wind_nx_tls_close")]
        private static extern void Close(nint connection);
        [DllImport("__Internal", EntryPoint = "wind_nx_tls_handshake")]
        private static extern uint Handshake(nint connection);
        [DllImport("__Internal", EntryPoint = "wind_nx_tls_read")]
        private static extern unsafe uint NativeRead(nint connection, void* buffer, uint size, out uint read);
        [DllImport("__Internal", EntryPoint = "wind_nx_tls_write")]
        private static extern unsafe uint NativeWrite(nint connection, void* buffer, uint size, out uint written);
    }
}