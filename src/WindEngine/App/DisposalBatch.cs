namespace WindEngine
{
    /// <summary>Attempts every cleanup step before reporting failures.</summary>
    public sealed class DisposalBatch
    {
        private readonly List<Exception> failures = new();
        public void Run(Action cleanup)
        {
            try
            {
                cleanup();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        public void Dispose(IDisposable resource)
        {
            if (resource != null)
            {
                Run(resource.Dispose);
            }
        }

        public void ThrowIfFailed(string message = "One or more cleanup operations failed.")
        {
            if (failures.Count != 0)
            {
                throw new AggregateException(message, failures);
            }
        }

        public static Exception Preserve(Exception original, Action cleanup)
        {
            try
            {
                cleanup();
                return original;
            }
            catch (Exception cleanupError)
            {
                return new AggregateException("Operation and cleanup both failed.", original, cleanupError);
            }
        }
    }
}
