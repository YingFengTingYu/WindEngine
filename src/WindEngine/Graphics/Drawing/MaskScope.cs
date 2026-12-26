namespace WindEngine.Graphics.Drawing
{
    internal sealed class MaskLayer(Mask shape, float x, float y, float sx, float sy, MaskLayer? parent)
    {
        internal readonly Mask Shape = shape;
        internal readonly float X = x, Y = y, ScaleX = sx, ScaleY = sy;
        internal readonly MaskLayer? Parent = parent;
        internal readonly int Depth = (parent?.Depth ?? 0) + 1;
    }

    /// <summary>A drawing-context-local clip. Dispose nested scopes from the inside out.</summary>
    public readonly ref struct MaskScope
    {
        private readonly DrawingContext graphics;
        private readonly MaskLayer layer;
        private readonly long generation;

        internal MaskScope(DrawingContext graphics, MaskLayer layer)
        {
            this.graphics = graphics;
            this.layer = layer;
            generation = graphics.Target.Generation;
        }

        public void Dispose()
        {
            if (graphics == null || graphics.Target.Generation != generation) return;
            DrawingState state = graphics.State;
            if (state.Mask == layer)
            {
                state.Mask = layer.Parent;
                return;
            }
            for (MaskLayer current = state.Mask; current != null; current = current.Parent)
            {
                if (current == layer) throw new InvalidOperationException("Dispose the inner mask first.");
            }
        }
    }
}
