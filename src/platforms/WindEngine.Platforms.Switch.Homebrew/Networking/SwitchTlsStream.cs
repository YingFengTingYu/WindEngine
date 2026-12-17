using static Libnx.Nx;
using System.Text;
using NX = Libnx;
using System.Buffers;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch.Homebrew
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
                    uint result = connection.Handshake();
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
                uint result = connection.Read(pinned.Pointer, (uint)buffer.Length, out count);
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
                uint result = connection.Write(pinned.Pointer, (uint)buffer.Length, out count);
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
        private sealed unsafe class TlsConnection : SafeHandle
        {
            private struct State
            {
                public NX.SslContext Context;
                public NX.SslConnection Connection;
                public int ReturnedFd;
            }

            private const int CertificateCapacity = 64 * 1024;
            private readonly Socket socket;
            private readonly byte[] hostname;
            private byte[] response = new byte[CertificateCapacity];
            private byte[] chain;
            private uint certificates;
            private bool authenticated;
            private State* Native => (State*)handle;

            internal TlsConnection(Socket socket, string host) : base(0, ownsHandle: true)
            {
                this.socket = socket;
                hostname = Encoding.UTF8.GetBytes(host + '\0');
                if (hostname.Length is < 2 or > 256 || host.Contains('\0')) throw new ArgumentException("Invalid TLS host.");
                SetHandle((nint)NativeMemory.AllocZeroed((nuint)sizeof(State)));
                Native->ReturnedFd = -1;
                try
                {
                    Check(sslInitialize(4), "initialize");
                    initialized = true;
                    uint versions = SslVersion_TlsV12;
                    if (hosversionAtLeast(11, 0, 0) != 0) versions |= SslVersion_TlsV13;
                    Check(sslCreateContext(&Native->Context, versions), "create context");
                    var connection = &Native->Connection;
                    Check(sslContextCreateConnection(&Native->Context, connection), "create connection");
                    Check(sslConnectionSetOption(connection, NX.SslOptionType.SslOptionType_DoNotCloseSocket, 1), "keep socket");
                    Native->ReturnedFd = socketSslConnectionSetSocketDescriptor(connection, checked((int)socket.Handle));
                    // libnx sets ENOENT when the service returns no duplicate descriptor.
                    if (Native->ReturnedFd < 0 && SystemNative_GetErrNo() != 2)
                        throw new IOException($"SSL socket setup failed (0x{socketGetLastResult():X8}).");
                    fixed (byte* name = hostname)
                        Check(sslConnectionSetHostName(connection, name, (uint)hostname.Length - 1), "host name");
                    Check(sslConnectionSetVerifyOption(connection,
                        SslVerifyOption_PeerCa | SslVerifyOption_HostName | SslVerifyOption_DateCheck), "verification");
                    Check(sslConnectionSetOption(connection, NX.SslOptionType.SslOptionType_GetServerCertChain, 1), "certificate chain");
                    Check(sslConnectionSetIoMode(connection, NX.SslIoMode.SslIoMode_NonBlocking), "nonblocking mode");
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private readonly bool initialized;
            public override bool IsInvalid => handle == 0;

            protected override bool ReleaseHandle()
            {
                if (Native->ReturnedFd >= 0) close(Native->ReturnedFd);
                if (serviceIsActive(&Native->Connection.s) != 0) sslConnectionClose(&Native->Connection);
                if (serviceIsActive(&Native->Context.s) != 0) sslContextClose(&Native->Context);
                NativeMemory.Free(Native);
                if (initialized) sslExit();
                socket.Dispose();
                return true;
            }

            internal uint Handshake()
            {
                uint size = 0, count = 0;
                uint result;
                fixed (byte* buffer = response)
                    result = sslConnectionDoHandshake(&Native->Connection, &size, &count, buffer, CertificateCapacity);
                // Nonblocking SSL can deliver certificates before the final successful call.
                if (size != 0)
                {
                    if (size > CertificateCapacity || count is 0 or > 32) throw new IOException("Invalid TLS certificate chain.");
                    var received = response.AsSpan(0, (int)size);
                    if (chain != null && (count != certificates || !received.SequenceEqual(chain)))
                        throw new IOException("TLS certificate chain changed during negotiation.");
                    chain ??= received.ToArray();
                    certificates = count;
                }
                if (result != 0) return result;
                if (chain == null || chain.Length < sizeof(NX.SslServerCertDetailHeader) + certificates * sizeof(NX.SslServerCertDetailEntry))
                    throw new IOException("Missing TLS certificate chain.");

                fixed (byte* buffer = chain, name = hostname)
                {
                    if (((NX.SslServerCertDetailHeader*)buffer)->cert_total != certificates)
                        throw new IOException("Invalid TLS certificate count.");
                    void** certs = stackalloc void*[(int)certificates];
                    uint* sizes = stackalloc uint[(int)certificates];
                    for (uint i = 0; i < certificates; i++)
                    {
                        Check(sslConnectionGetServerCertDetail(buffer, (uint)chain.Length, i, certs + i, sizes + i), "certificate");
                        nuint offset = (nuint)certs[i] - (nuint)buffer;
                        if (sizes[i] == 0 || offset >= (nuint)chain.Length || sizes[i] > (nuint)chain.Length - offset)
                            throw new IOException("Invalid TLS certificate bounds.");
                    }
                    // The portlibs mbedTLS build lacks threading support.
                    lock (verificationGate) Check(VerifyChain(certs, sizes, certificates, name), "certificate verification");
                }
                authenticated = true;
                response = chain = null;
                return 0;
            }

            internal uint Read(void* buffer, uint size, out uint count)
            {
                if (!authenticated) throw new IOException("Unauthenticated TLS read.");
                fixed (uint* read = &count) return sslConnectionRead(&Native->Connection, buffer, size, read);
            }

            internal uint Write(void* buffer, uint size, out uint count)
            {
                if (!authenticated) throw new IOException("Unauthenticated TLS write.");
                fixed (uint* written = &count) return sslConnectionWrite(&Native->Connection, buffer, size, written);
            }

            private static readonly Lock verificationGate = new();
            [DllImport("__Internal", EntryPoint = "wind_nx_verify_server_chain")]
            private static extern uint VerifyChain(void** certs, uint* sizes, uint count, byte* host);
            [DllImport("__Internal")] private static extern int SystemNative_GetErrNo();
            [DllImport("__Internal")] private static extern int close(int fd);
        }

        private static void Check(uint result, string operation)
        {
            if (result != 0) throw new IOException($"libnx TLS {operation} failed: 0x{result:X8}.");
        }
    }
}
