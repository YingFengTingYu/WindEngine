using WindEngine.UI.Core;

namespace WindEngine.UI.Input
{
    public sealed class UiActionContext
    {
        public UiActionContext(UiInputRouter inputRouter, UiNode node)
        {
            InputRouter = inputRouter;
            Node = node;
        }

        public UiInputRouter InputRouter { get; }
        public UiNode Node { get; }
    }
}
