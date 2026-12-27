namespace WindEngine.Platforms.BilibiliToy
{
    // Keep the fetched bytes in the browser and copy only the requested slice into WASM.
    internal sealed class BrowserAssetStream(IBrowserBridge bridge, string path) : Stream
    {
        private long position;
        private bool disposed;
        public override long Length { get; } = checked((long)bridge.GetAssetLength(path));
        public override long Position
        {
            get => this.position;
            set
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                this.position = value;
            }
        }

        public override bool CanRead => !this.disposed;
        public override bool CanSeek => !this.disposed;
        public override bool CanWrite => false;

        public override unsafe int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            int count = (int)Math.Min(buffer.Length, Math.Max(0, Length - this.position));
            if (count > 0)
            {
                fixed (byte* destination = buffer)
                    bridge.ReadAsset(path, this.position, unchecked((int)destination), count);
                this.position += count;
            }
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(Position + offset),
            SeekOrigin.End => checked(Length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            this.disposed = true;
            base.Dispose(disposing);
        }
    }
}
