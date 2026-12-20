#nullable enable annotations
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WindEngine.IO
{
    // 可读取数组或原生 resident 切片；不复制数据，也不拥有底层缓冲区。
    public sealed class ReadOnlyMemoryStream : Stream
    {
        private ReadOnlyMemory<byte> data;
        private readonly NativeResidentBuffer owner;
        private readonly int generation;
        private readonly SystemLock syncRoot;
        private int position;
        private bool disposed;
        private Task<int> lastReadTask;
        public ReadOnlyMemoryStream(ReadOnlyMemory<byte> data)
        {
            this.data = data;
            NativeResidentBuffer.TryGetOwner(data, out this.owner, out _, out _, out this.generation);
            this.syncRoot = this.owner?.SyncRoot ?? new SystemLock();
        }

        public override bool CanRead => !this.disposed;
        public override bool CanSeek => !this.disposed;
        public override bool CanWrite => false;

        public override long Length
        {
            get
            {
                EnsureActive();
                return this.data.Length;
            }
        }

        public override long Position
        {
            get
            {
                EnsureActive();
                return this.position;
            }

            set
            {
                EnsureActive();
                BclCompat.ThrowIfNegative(value);
                BclCompat.ThrowIfGreaterThan(value, int.MaxValue);
                this.position = (int)value;
            }
        }

        private void EnsureActive()
        {
            BclCompat.ThrowIfDisposed(this.disposed, this);
            this.owner?.EnsureGeneration(this.generation);
        }

        public override int Read(Span<byte> buffer)
        {
            lock (this.syncRoot)
            {
                EnsureActive();
                int count = Math.Min(buffer.Length, Math.Max(0, this.data.Length - this.position));
                if (count > 0)
                {
                    this.data.Span.Slice(this.position, count).CopyTo(buffer);
                    this.position += count;
                }

                return count;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            BclCompat.ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int ReadByte()
        {
            lock (this.syncRoot)
            {
                EnsureActive();
                return this.position < this.data.Length ? BclCompat.ReadAt(this.data.Span,this.position++) : -1;
            }
        }

        /// <summary>Reads the remaining UTF-8 text, detecting Unicode byte-order marks as StreamReader does.</summary>
        public string ReadUtf8TextToEnd()
        {
            lock (this.syncRoot)
            {
                EnsureActive();
                if (this.position >= this.data.Length) return string.Empty;
                var bytes = this.data.Span[this.position..];
                if (BclCompat.ReadAt(bytes,0) is 0xEF or 0xFF or 0xFE or 0)
                {
                    using var reader = new StreamReader(this, Encoding.UTF8, true, 1024, leaveOpen: true);
                    return reader.ReadToEnd();
                }
                string text = Encoding.UTF8.GetString(bytes);
                this.position = this.data.Length;
                return text;
            }
        }

        // 内存读取同步完成，不走 Stream 默认的线程池和中转缓冲区路径。
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            BclCompat.ValidateBufferArguments(buffer, offset, count);
            lock (this.syncRoot)
            {
                EnsureActive();
                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromCanceled<int>(cancellationToken);
                }

                int countRead = Read(buffer.AsSpan(offset, count));
                if (this.lastReadTask == null || this.lastReadTask.Result != countRead)
                {
                    this.lastReadTask = Task.FromResult(countRead);
                }

                return this.lastReadTask;
            }
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            lock (this.syncRoot)
            {
                EnsureActive();
                return cancellationToken.IsCancellationRequested ? BclCompat.FromCanceled<int>(cancellationToken) : new ValueTask<int>(Read(buffer.Span));
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long start = origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => Position,
                SeekOrigin.End => Length,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (offset > int.MaxValue - start)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }

            if (offset < -start)
            {
                throw new IOException("Cannot seek before the start of the stream.");
            }

            Position = start + offset;
            return Position;
        }

        public override void CopyTo(Stream destination, int bufferSize)
        {
            BclCompat.ValidateCopyToArguments(destination, bufferSize);
            lock (this.syncRoot)
            {
                EnsureActive();
                if (this.owner == null)
                {
                    if (this.position < this.data.Length)
                    {
                        int end = this.data.Length;
                        destination.Write(this.data.Span.Slice(this.position));
                        this.position = end;
                    }

                    return;
                }
            }

            // Resident 数据只在 Read 的锁内借用，不能交给可能释放或复用资源的目标流。
            base.CopyTo(destination, bufferSize);
        }

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            BclCompat.ValidateCopyToArguments(destination, bufferSize);
            lock (this.syncRoot)
            {
                EnsureActive();
                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromCanceled(cancellationToken);
                }

                if (this.owner == null)
                {
                    if (this.position >= this.data.Length)
                    {
                        return Task.CompletedTask;
                    }

                    ReadOnlyMemory<byte> remaining = this.data.Slice(this.position);
                    this.position = this.data.Length;
                    return destination.WriteAsync(remaining, cancellationToken).AsTask();
                }
            }

            // 不能跨 await 暴露原生内存；基类通过 ReadAsync 复制到租用缓冲区后再写入。
            return base.CopyToAsync(destination, bufferSize, cancellationToken);
        }

        public override void Flush()
        {
            EnsureActive();
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            EnsureActive();
            return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            throw new NotSupportedException();
        }

        public override void WriteByte(byte value)
        {
            throw new NotSupportedException();
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            lock (this.syncRoot)
            {
                this.disposed = true;
                this.data = ReadOnlyMemory<byte>.Empty;
                this.lastReadTask = null;
            }

            base.Dispose(disposing);
        }
    }
}
