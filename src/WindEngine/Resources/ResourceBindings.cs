#nullable enable annotations
namespace WindEngine.Resources
{

    /// <summary>A typed lookup for generated resource accessors. Logical names follow selections. Views also apply player overrides.</summary>
    public interface IResourceLookup
    {
        ResourceRef<T> Get<T>(ResourceId id) where T : class;
    }

    /// <summary>The new view was committed and is now owned by the bindings. Its predecessor failed to retire.</summary>
    public sealed class ResourceBindingCleanupException : AggregateException
    {
        internal ResourceBindingCleanupException(AggregateException failure)
            : base("Resource bindings were committed but cleanup failed.", failure.InnerExceptions) { }
    }

    /// <summary>Owns one active view and its stable logical handles. Apply only at an application-thread safe point.</summary>
    public sealed class ResourceBindings : IDisposable
    {
        internal interface ISlot
        {
            void Prepare(ResourceManager store);
            void Swap();
            void ReleasePending();
            void Close();
        }

        private readonly HashSet<ISlot> slots = [];
        private bool changing;
        public ResourceView? Current { get; private set; }

        public ResourceBindings(ResourceView initial)
        {
            initial.Store.CheckActive();
            Current = initial;
        }

        internal void Check()
        {
            if (changing)
            {
                throw new InvalidOperationException("Bindings are being updated.");
            }

            BclCompat.ThrowIfDisposed(Current == null, this);
            Current.Store.CheckActive();
        }

        public ResourceHandle<T> Bind<T>(ResourceId id) where T : class
        {
            Check();
            var handle = new ResourceHandle<T>(this, id, Current.Get<T>(id).Load(), Current.Store);
            slots.Add(handle);
            return handle;
        }

        internal void Remove(ISlot slot)
        {
            if (Current?.Store.IsDisposed != true)
            {
                Check();
            }

            slots.Remove(slot);
        }

        /// <summary>Acquires every replacement before committing. The caller owns next until the swap succeeds.</summary>
        public void Apply(ResourceView next, Action? beforeCommit = null)
        {
            Check();
            next.Store.CheckActive();
            if (ReferenceEquals(next, Current))
            {
                return;
            }

            if (!Current.Store.SameOwner(next.Store))
            {
                throw new ArgumentException("View belongs to a different manager.");
            }

            changing = true;
            try
            {
                try
                {
                    foreach (var slot in slots)
                    {
                        slot.Prepare(next.Store);
                    }

                    beforeCommit?.Invoke();
                }
                catch (Exception error)
                {
                    throw DisposalBatch.Preserve(error, () => Clean(null));
                }
                var old = Current;
                foreach (var slot in slots)
                {
                    slot.Swap();
                }

                Current = next;
                try { Clean(old); }
                catch (AggregateException error) { throw new ResourceBindingCleanupException(error); }
            }
            finally { changing = false; }
        }

        private void Clean(ResourceView old)
        {
            var batch = new DisposalBatch();
            foreach (var slot in slots)
            {
                batch.Run(slot.ReleasePending);
            }

            batch.Dispose(old);
            batch.ThrowIfFailed("Failed to release resource bindings.");
        }

        public void Dispose()
        {
            if (Current == null)
            {
                return;
            }

            if (changing)
            {
                throw new InvalidOperationException("Bindings are being updated.");
            }

            if (!Current.Store.IsDisposed)
            {
                Current.Store.CheckThread();
            }

            var batch = new DisposalBatch();
            var old = Current;
            Current = null;
            foreach (var slot in slots)
            {
                batch.Run(slot.Close);
            }

            slots.Clear();
            batch.Dispose(old);
            batch.ThrowIfFailed();
        }
    }

    /// <summary>Value follows the active view. Acquire a separate lease to retain a version beyond a swap.</summary>
    public sealed class ResourceHandle<T> : IDisposable, ResourceBindings.ISlot where T : class
    {
        private readonly ResourceBindings? bindings;
        private readonly ResourceVariant? exact;
        private ResourceManager store, nextStore;
        private ResourceLease<T> current, pending;
        public ResourceId Id { get; }
        public T Value => (current ?? throw new ObjectDisposedException(nameof(ResourceHandle<T>))).Value;
        internal ResourceHandle(ResourceBindings? owner, ResourceId id, ResourceLease<T> lease, ResourceManager manager, ResourceVariant? exact = null)
        {
            (bindings, Id, current) = (owner, id, lease);
            this.exact = exact;
            store = manager;
            store.LiveSlots.Add(this);
        }

        void ResourceBindings.ISlot.Prepare(ResourceManager next)
        {
            pending = (exact != null ? next.GetExact<T>(Id, exact) : next.Get<T>(Id)).Load();
            nextStore = next;
        }
        void ResourceBindings.ISlot.Swap()
        {
            (current, pending) = (pending, current);
            if (nextStore == store) return;
            store.LiveSlots.Remove(this);
            store = nextStore;
            store.LiveSlots.Add(this);
        }
        void ResourceBindings.ISlot.ReleasePending()
        {
            var old = pending;
            pending = null;
            old?.Dispose();
        }

        void ResourceBindings.ISlot.Close() => Close();
        private void Close()
        {
            store.LiveSlots.Remove(this);
            var old = current;
            current = null;
            old?.Dispose();
        }
        public void Dispose()
        {
            if (current == null)
            {
                return;
            }

            bindings?.Remove(this);
            Close();
        }
    }
}
