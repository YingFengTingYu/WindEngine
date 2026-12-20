using WindEngine.Graphics.Drawing;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Input
{
    public readonly record struct UiDropContext(UiNode Source, UiNode Target, object Payload, UiPoint? Position);

    /// <summary>Opt a node into local UI drag and drop as a source, target, or both.</summary>
    public sealed class UiDragDropBehavior
    {
        /// <summary>Return the current payload at pickup, or null to leave normal input in effect.</summary>
        public Func<object?>? CreatePayload { get; set; }
        /// <summary>Check whether a drop is allowed. May be evaluated repeatedly while previewing.</summary>
        public Func<UiDropContext, bool>? CanDrop { get; set; }
        public Action<UiDropContext>? Dropped { get; set; }
        public Color HighlightColor { get; set; } = new Color(235, 211, 91);
    }
}
