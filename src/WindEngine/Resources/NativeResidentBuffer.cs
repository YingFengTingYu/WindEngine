using System;
using System.Buffers;
using System.Runtime.InteropServices;

namespace WindEngine.Resources
{
    // Pool 拥有数据；Memory 和字体切片仅借用，不延长资源的有效期。
    public sealed unsafe class NativeResidentBuffer : MemoryManager<byte>
    {
        private readonly BufferHandle handle;
        private bool disposed;
        private GenerationMemory memoryView;
        internal System.Threading.Lock SyncRoot { get; } = new();

        internal event Action<NativeResidentBuffer> Invalidated;
        private volatile int generation;
        internal int Generation => generation;
        public int Length { get; }
        private GenerationMemory CurrentView
        {
            get
            {
                lock (SyncRoot)
                {
                    ObjectDisposedException.ThrowIf(disposed, this);
                    return memoryView ??= new GenerationMemory(this, Generation);
                }
            }
        }

        internal object GenerationIdentity => CurrentView;
        public override Memory<byte> Memory => CurrentView.Memory;

        internal static bool TryGetOwner(ReadOnlyMemory<byte> memory, out NativeResidentBuffer owner, out int start, out int length, out int generation)
        {
            if (MemoryMarshal.TryGetMemoryManager(memory, out GenerationMemory view, out start, out length))
            {
                owner = view.Owner;
                generation = view.Generation;
                return true;
            }

            owner = null;
            generation = 0;
            return false;
        }

        public NativeResidentBuffer(int length)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            Length = length;
            this.handle = new BufferHandle(length);
        }

        public override Span<byte> GetSpan()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return new Span<byte>((void*)this.handle.DangerousGetHandle(), Length);
        }

        internal void EnsureGeneration(int generation)
        {
            ObjectDisposedException.ThrowIf(this.disposed || Generation != generation, this);
        }

        internal byte* GetPointer(int offset)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, Length);
            return (byte*)this.handle.DangerousGetHandle() + offset;
        }

        // 必须在释放或将同一 Pool 实例交给另一组之前调用。
        internal void InvalidateContents()
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                generation++;
                this.memoryView = null;
            }

            // 不持有缓冲区锁调用字体缓存，避免与缓存 -> 字体源的加锁顺序相反。
            NotifyInvalidated();
        }

        private void NotifyInvalidated()
        {
            if (Invalidated is not { } listeners) return;
            DisposalBatch cleanup = new();
            foreach (Action<NativeResidentBuffer> listener in listeners.GetInvocationList())
                cleanup.Run(() => listener(this));
            cleanup.ThrowIfFailed();
        }

        public override MemoryHandle Pin(int elementIndex = 0)
        {
            lock (SyncRoot)
            {
                byte* pointer = GetPointer(elementIndex);
                bool added = false;
                this.handle.DangerousAddRef(ref added);
                return new MemoryHandle(pointer, default, this);
            }
        }

        public override void Unpin()
        {
            this.handle.DangerousRelease();
        }

        protected override void Dispose(bool disposing)
        {
            lock (SyncRoot)
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                generation++;
                this.memoryView = null;
            }

            try
            {
                NotifyInvalidated();
            }
            finally
            {
                Invalidated = null;
                this.handle.Dispose();
            }
        }

        // 每次复用都产生新视图；旧 ReadOnlyMemory 即使稍后才转成 Stream 也不能读取新组。
        private sealed class GenerationMemory : MemoryManager<byte>
        {
            internal NativeResidentBuffer Owner { get; }
            internal int Generation { get; }

            internal GenerationMemory(NativeResidentBuffer owner, int generation)
            {
                Owner = owner;
                Generation = generation;
            }

            public override Span<byte> GetSpan()
            {
                Owner.EnsureGeneration(Generation);
                return Owner.GetSpan();
            }

            public override MemoryHandle Pin(int elementIndex = 0)
            {
                lock (Owner.SyncRoot)
                {
                    Owner.EnsureGeneration(Generation);
                    return Owner.Pin(elementIndex);
                }
            }

            public override void Unpin()
            {
                Owner.Unpin();
            }

            protected override void Dispose(bool disposing)
            {
            }
        }

        private sealed class BufferHandle : SafeHandle
        {
            private readonly int length;
            public BufferHandle(int length) : base(IntPtr.Zero, true)
            {
                this.length = length;
                SetHandle((IntPtr)NativeMemory.Alloc((nuint)Math.Max(1, length)));
                if (length > 0)
                {
                    GC.AddMemoryPressure(length);
                }
            }

            public override bool IsInvalid => this.handle == IntPtr.Zero;

            protected override bool ReleaseHandle()
            {
                NativeMemory.Free((void*)this.handle);
                if (this.length > 0)
                {
                    GC.RemoveMemoryPressure(this.length);
                }

                return true;
            }
        }
    }
}
