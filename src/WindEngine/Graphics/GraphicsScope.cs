namespace WindEngine
{
    /// <summary>Temporarily borrows a drawing surface and restores the preceding render target on disposal.</summary>
    /// <remarks>Use in a using statement. Do not retain the Graphics past the scope or return it manually.</remarks>
    public readonly ref struct GraphicsScope
    {
        private readonly Graphics graphics;
        private readonly long generation;
        private readonly HRenderContext previous;

        internal GraphicsScope(Graphics graphics, HRenderContext previous)
        {
            this.graphics = graphics;
            generation = graphics.Target.Generation;
            this.previous = previous;
        }

        // A copied scope must not return a later rental of the same surface.
        private bool IsActive => graphics != null && graphics.Target.Active && graphics.Target.Generation == generation;

        public Graphics Graphics => IsActive ? graphics : throw new ObjectDisposedException(nameof(GraphicsScope));

        public void Dispose()
        {
            if (IsActive) graphics.Context.GraphicsPool.Release(graphics, previous);
        }
    }
}
