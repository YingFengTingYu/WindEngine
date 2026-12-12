using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Drawing
{
    /// <summary>Temporarily borrows a drawing surface and restores the preceding render target on disposal.</summary>
    /// <remarks>Use in a using statement. Do not retain the DrawingContext past the scope or return it manually.</remarks>
    public readonly ref struct GraphicsScope
    {
        private readonly DrawingContext graphics;
        private readonly long generation;
        private readonly RenderTargetBinding previous;

        internal GraphicsScope(DrawingContext graphics, RenderTargetBinding previous)
        {
            this.graphics = graphics;
            generation = graphics.Target.Generation;
            this.previous = previous;
        }

        // A copied scope must not return a later rental of the same surface.
        private bool IsActive => graphics != null && graphics.Target.Active && graphics.Target.Generation == generation;

        public DrawingContext Graphics => IsActive ? graphics : throw new ObjectDisposedException(nameof(GraphicsScope));

        public void Dispose()
        {
            if (IsActive) graphics.Context.GraphicsPool.Release(graphics, previous);
        }
    }
}
