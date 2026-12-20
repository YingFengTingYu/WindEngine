using WindEngine.UI.Core;

namespace WindEngine.UI.Input
{
    // 页面内共享同一实例的节点构成一组，方向导航返回该组时恢复最后的焦点。
    public sealed class UiNavigationGroup
    {
        public UiNavigationGroup(UiNavigationGroup? parent = null)
        {
            Parent = parent;
        }

        public UiNavigationGroup? Parent { get; }
        /// <summary>Set to null to forget the saved destination. Restoring focus also checks reachability.</summary>
        public UiNode? LastFocusedNode
        {
            get => lastFocusedNode;
            set
            {
                if (value != null && !Contains(value))
                {
                    throw new ArgumentException("The node does not belong to this navigation group.", nameof(value));
                }

                lastFocusedNode = value;
            }
        }

        private UiNode lastFocusedNode;

        public bool Contains(UiNode? node)
        {
            for (UiNavigationGroup group = node?.Navigation.Group; group != null; group = group.Parent)
            {
                if (group == this)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
