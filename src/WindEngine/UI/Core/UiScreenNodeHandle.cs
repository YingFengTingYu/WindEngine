using System;
using WindEngine.Fonts;
using WindEngine.UI.Input;

namespace WindEngine.UI.Core
{
    public sealed class UiScreenNodeHandle : IDisposable
    {
        private UiManager manager;
        internal UiScreenNodeHandle(UiManager manager, UiNode rootNode)
        {
            this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
            RootNode = rootNode ?? throw new ArgumentNullException(nameof(rootNode));
        }

        public UiNode RootNode { get; }
        public UiInputRouter InputRouter => this.manager?.ScreenInputRouter;
        public bool IsDisposed => this.manager == null;

        public void BringToFront()
        {
            this.manager?.BringScreenNodeToFront(RootNode);
        }

        public void SetFocused()
        {
            UiManager managerToFocus = this.manager;
            if (managerToFocus != null)
            {
                managerToFocus.SetFocusedRoot(managerToFocus.ScreenRoot);
            }
        }

        public void ClearFocused()
        {
            UiManager managerToClear = this.manager;
            if (managerToClear != null)
            {
                managerToClear.ClearFocusedRoot(managerToClear.ScreenRoot);
            }
        }

        public void FocusDefault()
        {
            this.manager?.FocusScreenNodeDefault(RootNode);
        }

        public void SetDebugDrawEnabled(bool enabled)
        {
            this.manager?.SetScreenDebugDrawEnabled(enabled);
        }

        public void SetDebugFont(Font font)
        {
            this.manager?.SetScreenDebugFont(font);
        }

        public void Dispose()
        {
            UiManager managerToDispose = this.manager;
            this.manager = null;
            managerToDispose?.RemoveScreenNode(RootNode);
        }
    }
}
