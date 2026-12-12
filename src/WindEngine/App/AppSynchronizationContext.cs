namespace WindEngine.App
{
    /// <summary>Routes captured async continuations to an application's Core loop.</summary>
    public sealed class AppSynchronizationContext : SynchronizationContext
    {
        public AppLoop Loop { get; }

        internal AppSynchronizationContext(AppLoop loop)
        {
            Loop = loop;
        }

        public override void Post(SendOrPostCallback callback, object state)
        {
            ArgumentNullException.ThrowIfNull(callback);
            // Native shutdown may outlive an external I/O operation. A retired context must
            // never execute its continuation on the pool or touch already released graphics.
            Loop.TryPost(() => callback(state));
        }

        public override void Send(SendOrPostCallback callback, object state)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (!Loop.CheckAccess())
            {
                throw new NotSupportedException("Cross-thread Send is not supported. Await AppLoop.InvokeAsync instead.");
            }

            ObjectDisposedException.ThrowIf(Loop.Lifetime.IsCancellationRequested, Loop);
            Loop.Invoke(() => callback(state));
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}
