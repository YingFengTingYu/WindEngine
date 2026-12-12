namespace WindEngine.Drawing
{
    internal sealed class GraphicsPool(RenderContext context)
    {
        private readonly Stack<Graphics> available = new();
        public int Count => available.Count;
        public void Clear() => available.Clear();

        public Graphics Create(HRenderContext target) => Rent(target, null, false, context.RenderDevice.GetCurrentContext());

        public GraphicsScope Borrow(HRenderContext target, Graphics source = null)
        {
            HRenderContext previous = context.RenderDevice.GetCurrentContext();
            Graphics graphics = Rent(target, source, true, previous);
            return new GraphicsScope(graphics, previous);
        }

        private Graphics Rent(HRenderContext target, Graphics source, bool temporary, HRenderContext previous)
        {
            ObjectDisposedException.ThrowIf(context.IsDisposed, context);
            Graphics graphics = available.TryPop(out Graphics spare) ? spare : new Graphics(context);
            try
            {
                graphics.Target.Open(target, source?.RenderContext ?? HRenderContext.Screen, temporary);
                if (source == null) graphics.State.Reset(graphics.Target.Bounds);
                else graphics.State.CopyFrom(source.State);
                return graphics;
            }
            catch (Exception error)
            {
                try
                {
                    Release(graphics, previous);
                }
                catch (Exception cleanupError)
                {
                    throw new AggregateException(error, cleanupError);
                }
                throw;
            }
        }

        public void Return(Graphics graphics)
        {
            if (!graphics.Target.Active) return;
            if (graphics.Target.Borrowed)
                throw new InvalidOperationException("Return a borrowed Graphics by disposing its scope.");
            Release(graphics, null);
        }

        public void Release(Graphics graphics, HRenderContext? previous)
        {
            try
            {
                graphics.State.Unwind(context.IsDisposed ? null : context.RenderDevice);
            }
            finally
            {
                graphics.State.Reset(default);
                graphics.Target.Close(previous);
            }
            if (!context.IsDisposed) available.Push(graphics);
        }
    }
}
