using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Drawing
{
    internal sealed class GraphicsPool(RenderContext context)
    {
        private readonly Stack<DrawingContext> available = new();
        public int Count => available.Count;
        public void Clear() => available.Clear();

        public DrawingContext Create(RenderTargetBinding target) => Rent(target, null, false, context.RenderDevice.CurrentTargets);

        public GraphicsScope Borrow(RenderTargetBinding target, DrawingContext source = null)
        {
            RenderTargetBinding previous = context.RenderDevice.CurrentTargets;
            DrawingContext graphics = Rent(target, source, true, previous);
            return new GraphicsScope(graphics, previous);
        }

        private DrawingContext Rent(RenderTargetBinding target, DrawingContext source, bool temporary, RenderTargetBinding previous)
        {
            ObjectDisposedException.ThrowIf(context.IsDisposed, context);
            DrawingContext graphics = available.TryPop(out DrawingContext spare) ? spare : new DrawingContext(context);
            try
            {
                graphics.Target.Open(target, temporary);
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

        public void Return(DrawingContext graphics)
        {
            if (!graphics.Target.Active) return;
            if (graphics.Target.Borrowed)
                throw new InvalidOperationException("Return a borrowed DrawingContext by disposing its scope.");
            Release(graphics, null);
        }

        public void Release(DrawingContext graphics, RenderTargetBinding? previous)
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
