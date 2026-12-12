using System;
using WindEngine.UI.Input;

namespace WindEngine.UI.Core
{
    public sealed class UiRootHandle : IDisposable
    {
        private UiManager manager;
        internal UiRootHandle(UiManager manager, UiRoot root)
        {
            this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
            Root = root ?? throw new ArgumentNullException(nameof(root));
        }

        public UiRoot Root { get; }
        public UiNode RootNode => Root.RootNode;
        public UiInputRouter InputRouter => Root.InputRouter;
        public bool IsDisposed => this.manager == null;

        public void BringToFront()
        {
            this.manager?.BringRootToFront(Root);
        }

        public void SetFocused()
        {
            this.manager?.SetFocusedRoot(Root);
        }

        public void ClearFocused()
        {
            this.manager?.ClearFocusedRoot(Root);
        }

        public void FocusDefault()
        {
            SetFocused();
            if (!IsDisposed) Root.FocusDefault();
        }

        internal void Detach() => this.manager = null;

        public void Dispose()
        {
            UiManager managerToDispose = this.manager;
            this.manager = null;
            managerToDispose?.UnregisterRoot(Root);
        }
    }
}
