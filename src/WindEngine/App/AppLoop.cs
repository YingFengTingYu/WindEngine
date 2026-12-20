#nullable enable annotations
namespace WindEngine.App
{
    /// <summary>A host wake failed after work was queued. A posted action can still run. Do not repost it.</summary>
    public sealed class AppLoopWakeException : InvalidOperationException
    {
        internal AppLoopWakeException(Exception cause) : base("Application loop wake failed. Pending posts remain queued.", cause) { }
    }

    /// <summary>
    /// Owns one application's execution thread and continuation queue. The host drives it;
    /// no additional thread, reflection or platform synchronization context is required.
    /// </summary>
    public sealed class AppLoop : IDisposable
    {
        private readonly int ownerThreadId = Environment.CurrentManagedThreadId;
        private readonly SystemLock gate = new();
        private readonly Queue<WorkItem> pending = new();
        private readonly CancellationTokenSource lifetime = new();
        private readonly CancellationToken lifetimeToken;
        private Action? wake;
        private bool wakePending;
        private bool pumping;
        private bool inCallback;
        private bool notifyingOwner;
        private readonly SystemLock wakeGate = new();
        private bool stopping;
        internal bool IsStopping => Volatile.Read(ref stopping);
        private bool disposed;
        internal static AppLoop Current =>
            System.Threading.SynchronizationContext.Current is AppSynchronizationContext context && context.Loop.CheckAccess()
                ? context.Loop : null;
        internal Application Application { get; private set; }
        public AppSynchronizationContext SynchronizationContext { get; }
        internal bool InCallback => inCallback;
        internal bool IsPumping => pumping || notifyingOwner;
        public CancellationToken Lifetime => lifetimeToken;
        public int MaxCallbacksPerPump { get; }
        /// <summary>Whether a worker may block waiting for a synchronous callback on the owning thread.</summary>
        public bool SupportsSynchronousCrossThreadDispatch { get; init; } = true;
        public bool IsDisposed => Volatile.Read(ref disposed);
        public bool HasPendingWork
        {
            get
            {
                lock (gate)
                {
                    return pending.Count != 0;
                }
            }
        }

        /// <param name="wake">Schedules a future host pump. Must be thread-safe, nonblocking,
        /// and must not execute the pump inline. Serialized with shutdown.</param>
        /// <param name="maxCallbacksPerPump">Maximum number of queued callbacks to run in one pump.</param>
        public AppLoop(Action? wake = null, int maxCallbacksPerPump = 256)
        {
            BclCompat.ThrowIfLessThan(maxCallbacksPerPump, 1);
            this.wake = wake;
            MaxCallbacksPerPump = maxCallbacksPerPump;
            lifetimeToken = lifetime.Token;
            SynchronizationContext = new AppSynchronizationContext(this);
        }

        public bool CheckAccess() => Environment.CurrentManagedThreadId == ownerThreadId;

        public void VerifyAccess()
        {
            if (!CheckAccess())
            {
                throw new InvalidOperationException("Use the owning application's loop thread.");
            }
        }

        /// <summary>Installs the Core context for a synchronous engine or native input callback.</summary>
        public Scope Enter()
        {
            VerifyAccess();
            BclCompat.ThrowIfDisposed(IsDisposed, this);
            return new Scope(SynchronizationContext);
        }

        /// <summary>Changes the platform wake hook without changing the loop's owner thread.</summary>
        public void SetWakeCallback(Action? callback)
        {
            VerifyAccess();
            lock (wakeGate)
            lock (gate)
            {
                BclCompat.ThrowIfDisposed(stopping, this);
                wake = callback;
                wakePending = false;
            }
            RequestWake();
        }

        internal void VerifyAvailable()
        {
            VerifyAccess();
            BclCompat.ThrowIfDisposed(stopping, this);
            if (Application != null)
                throw new InvalidOperationException("An AppLoop belongs to exactly one application.");
        }

        internal void Attach(Application application)
        {
            VerifyAvailable();
            Application = application;
        }

        internal void Detach()
        {
            Application = null;
            Volatile.Write(ref disposed, true);
            lifetime.Dispose();
        }

        internal void BeginCallback()
        {
            lock (gate)
            {
                if (inCallback) throw new InvalidOperationException("Lifecycle callbacks cannot be nested.");
                inCallback = true;
            }
        }

        internal void EndCallback()
        {
            lock (gate) inCallback = false;
            RequestWake();
        }

        /// <summary>Always queues the callback, including calls made on the loop thread.</summary>
        public void Post(Action callback)
        {
            BclCompat.ThrowIfNull(callback);
            Enqueue(new PostedWork(callback));
        }

        public bool TryPost(Action callback)
        {
            BclCompat.ThrowIfNull(callback);
            return Enqueue(new PostedWork(callback), false);
        }

        public Task InvokeAsync(Action callback, CancellationToken cancellationToken = default)
        {
            BclCompat.ThrowIfNull(callback);
            return InvokeAsync(() =>
            {
                callback();
                return true;
            }, cancellationToken);
        }

        public Task<T> InvokeAsync<T>(Func<T> callback, CancellationToken cancellationToken = default)
        {
            BclCompat.ThrowIfNull(callback);
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<T>(cancellationToken);
            }

            InvokedWork<T> work = new(callback, cancellationToken);
            try
            {
                Enqueue(work);
            }
            catch
            {
                work.Cancel();
                throw;
            }

            return work.Task;
        }

        /// <summary>Cancellation stops the wait. Already started work must observe the token itself.</summary>
        public Task InvokeAsync(Func<Task> callback, CancellationToken cancellationToken = default) =>
            InvokeAsync<Task>(callback, cancellationToken).Unwrap().WaitAsync(cancellationToken).WaitAsync(Lifetime);
        public Task<T> InvokeAsync<T>(Func<Task<T>> callback, CancellationToken cancellationToken = default) =>
            InvokeAsync<Task<T>>(callback, cancellationToken).Unwrap().WaitAsync(cancellationToken).WaitAsync(Lifetime);

        /// <summary>
        /// Compatibility bridge for synchronous native/graphics APIs. Application code should
        /// use InvokeAsync; never block the loop while waiting for a worker which invokes it.
        /// </summary>
        public void Invoke(Action callback)
        {
            BclCompat.ThrowIfNull(callback);
            Invoke(() =>
            {
                callback();
                return true;
            });
        }

        public T Invoke<T>(Func<T> callback)
        {
            BclCompat.ThrowIfNull(callback);
            if (CheckAccess())
            {
                using Scope scope = Enter();
                return callback();
            }

            if (!SupportsSynchronousCrossThreadDispatch)
            {
                throw new NotSupportedException("This host does not support synchronous cross-thread dispatch.");
            }

            return InvokeAsync(callback).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Executes a bounded snapshot, even while drawing is paused. Callbacks posted by that
        /// snapshot wait for another pump; Pump does not mean a new simulation/render frame.
        /// </summary>
        public int Pump()
        {
            VerifyAccess();
            if (IsPumping || inCallback || IsDisposed)
            {
                return 0;
            }

            int count;
            lock (gate)
            {
                wakePending = false;
                if (stopping || pending.Count == 0)
                {
                    return 0;
                }

                count = Math.Min(pending.Count, MaxCallbacksPerPump);
                pumping = true;
            }

            DisposalBatch failures = new();
            int executed = 0;
            try
            {
                for (int index = 0; index < count; index++)
                {
                    WorkItem work;
                    lock (gate)
                    {
                        if (stopping || pending.Count == 0)
                        {
                            break;
                        }

                        work = pending.Dequeue();
                    }

                    using Scope scope = Enter();
                    failures.Run(work.Execute);
                    executed++;
                }
            }
            finally
            {
                lock (gate) pumping = false;
                failures.Run(RequestWake);
            }

            try { failures.ThrowIfFailed("Application loop callbacks failed."); }
            catch (Exception error) when (Application != null)
            {
                throw DisposalBatch.Preserve(error, Application.Dispose);
            }
            return executed;
        }

        private bool Enqueue(WorkItem work, bool throwWhenStopped = true)
        {
            lock (gate)
            {
                if (stopping)
                {
                    if (throwWhenStopped)
                    {
                        throw new ObjectDisposedException(nameof(AppLoop));
                    }

                    return false;
                }

                pending.Enqueue(work);
                if (!NeedsWake) return true;
            }
            RequestWake();
            return true;
        }

        // Evaluate under gate. Never call native code while holding the queue lock.
        private bool NeedsWake => !wakePending && !stopping && pending.Count != 0 && wake != null && !pumping && !inCallback;

        private void RequestWake()
        {
            lock (gate)
            {
                if (!NeedsWake) return;
            }
            lock (wakeGate)
            {
                Action callback;
                lock (gate)
                {
                    if (!NeedsWake) return;
                    wakePending = true;
                    callback = wake;
                }

                bool owner = CheckAccess();
                if (owner) notifyingOwner = true;
                try { callback(); }
                catch (Exception error)
                {
                    lock (gate) wakePending = false;
                    throw new AppLoopWakeException(error);
                }
                finally
                {
                    if (owner) notifyingOwner = false;
                }
            }
        }

        // Close admission immediately, even if a frame must finish unwinding
        // before the application can safely cancel and release its services.
        internal void CloseQueue()
        {
            VerifyAccess();
            lock (wakeGate)
            lock (gate)
            {
                stopping = true;
                wake = null;
            }
        }

        internal void Stop()
        {
            CloseQueue();
            WorkItem[] canceled;
            lock (gate)
            {
                canceled = pending.ToArray();
                pending.Clear();
            }

            DisposalBatch failures = new();
            foreach (WorkItem work in canceled)
            {
                failures.Run(work.Cancel);
            }

            failures.Run(lifetime.Cancel);
            failures.ThrowIfFailed("Application loop cancellation failed.");
        }

        public void Dispose()
        {
            VerifyAccess();
            if (IsDisposed) return;
            if (Application != null)
            {
                Application.Dispose();
                return;
            }
            if (stopping) return;
            try { Stop(); }
            finally { Detach(); }
        }

        public readonly struct Scope : IDisposable
        {
            private readonly SynchronizationContext previous;
            private readonly AppLoop loop;
            internal Scope(AppSynchronizationContext context)
            {
                previous = System.Threading.SynchronizationContext.Current;
                loop = context.Loop;
                System.Threading.SynchronizationContext.SetSynchronizationContext(context);
            }

            public void Dispose()
            {
                if (loop != null)
                {
                    loop.VerifyAccess();
                    System.Threading.SynchronizationContext.SetSynchronizationContext(previous);
                }
            }
        }

        private abstract class WorkItem
        {
            public abstract void Execute();
            public virtual void Cancel() { }
        }

        private sealed class PostedWork(Action callback) : WorkItem
        {
            public override void Execute() => callback();
        }

        private sealed class InvokedWork<T> : WorkItem
        {
            private readonly Func<T> callback;
            private readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly CancellationToken cancellation;
            private CancellationTokenRegistration registration;
            private int state;
            public Task<T> Task => completion.Task;

            public InvokedWork(Func<T> callback, CancellationToken cancellation)
            {
                this.callback = callback;
                this.cancellation = cancellation;
                registration = cancellation.UnsafeRegister(static item => ((InvokedWork<T>)item).Cancel(), this);
            }

            public override void Execute()
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0)
                {
                    DisposeRegistration(registration);
                    return;
                }

                DisposeRegistration(registration);
                try
                {
                    completion.TrySetResult(callback());
                }
                catch (OperationCanceledException error)
                {
                    completion.TrySetCanceled(error.CancellationToken);
                }
                catch (Exception error)
                {
                    completion.TrySetException(error);
                }
            }

            private static void DisposeRegistration(CancellationTokenRegistration registration)
            {
#if NETSTANDARD2_1
                registration.Dispose();
#else
                registration.Unregister();
#endif
            }

            public override void Cancel()
            {
                if (Interlocked.CompareExchange(ref state, 2, 0) == 0)
                {
                    completion.TrySetCanceled(cancellation.IsCancellationRequested ? cancellation : new CancellationToken(true));
                }

                DisposeRegistration(registration);
            }
        }
    }
}
