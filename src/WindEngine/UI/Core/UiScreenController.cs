using WindEngine.Input;
using System;
using WindEngine.Fonts;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Core
{
    public abstract class UiScreenController : IDisposable
    {
        private readonly UiInputRouter detachedInputRouter;
        private readonly UiNode rootNode;
        private bool debugDrawEnabled;
        private Font debugFont;
        private bool disabled;
        private bool focusDefaultWhenAdded;
        private UiScreenNodeHandle screenNodeHandle;
        private bool visible = true;
        protected UiScreenController(UiNode rootNode)
        {
            this.rootNode = rootNode ?? throw new ArgumentNullException(nameof(rootNode));
            this.rootNode.Layout = UiLayoutSpec.Fill();
            this.detachedInputRouter = new UiInputRouter(this.rootNode);
        }

        public UiNode RootNode => this.rootNode;
        public UiInputRouter InputRouter => this.screenNodeHandle?.InputRouter ?? this.detachedInputRouter;

        public bool Visible
        {
            get => this.visible;
            set
            {
                this.visible = value;
                RootNode.Visible = value;
            }
        }

        public bool Disabled
        {
            get => this.disabled;
            set
            {
                this.disabled = value;
                RootNode.Enabled = !value;
            }
        }

        public int X { get; private set; }
        public int Y { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public Rect FullRect { get; protected set; }
        public bool IsAdded => this.screenNodeHandle is { IsDisposed: false };

        public bool DebugDrawEnabled
        {
            get => this.debugDrawEnabled;
            set
            {
                this.debugDrawEnabled = value;
                this.screenNodeHandle?.SetDebugDrawEnabled(value);
            }
        }

        public Font? DebugFont
        {
            get => this.debugFont;
            set
            {
                this.debugFont = value;
                this.screenNodeHandle?.SetDebugFont(value);
            }
        }

        protected virtual bool IsMouseVisible => true;

        public virtual void AddedToManager(UiManager manager)
        {
            UpdateRootNodeLayout();
            this.screenNodeHandle?.Dispose();
            // Publish the handle before calling virtual Resize, which may close this screen.
            Rect? initial = null;
            UiScreenNodeHandle handle = null;
            void ViewportChanged(Rect bounds)
            {
                if (handle == null) initial = bounds;
                else Resize(bounds);
            }
            this.screenNodeHandle = handle = manager.AddScreenNode(RootNode, OnUpdate, ViewportChanged, OnKeyDown, OnKeyChar,
                () => Visible, () => Disabled, () => IsMouseVisible);
            try
            {
                if (initial.HasValue) Resize(initial.Value);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, handle.Dispose);
            }
            if (handle.IsDisposed) return;
            this.screenNodeHandle.SetDebugDrawEnabled(this.debugDrawEnabled);
            this.screenNodeHandle.SetDebugFont(this.debugFont);
            this.screenNodeHandle.BringToFront();
            UiNode pendingFocusedNode = this.detachedInputRouter.FocusedNode;
            this.detachedInputRouter.SetFocus(null);
            if (handle.IsDisposed) return;
            if (pendingFocusedNode != null && InputRouter.CanFocus(pendingFocusedNode))
            {
                this.screenNodeHandle.SetFocused();
                InputRouter.SetFocus(pendingFocusedNode);
                return;
            }

            if (this.focusDefaultWhenAdded)
            {
                this.screenNodeHandle.FocusDefault();
            }
        }

        public virtual void RemovedFromManager()
        {
            var handle = this.screenNodeHandle;
            this.screenNodeHandle = null;
            if (handle == null) return;
            handle.Dispose();
            OnRemovedFromManager();
        }

        public virtual void Resize(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = Math.Max(0, width);
            Height = Math.Max(0, height);
            FullRect = new Rect(0, 0, Width, Height);
            UpdateRootNodeLayout();
        }

        public void Resize(Rect rect)
        {
            Resize(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public virtual void Move(int x, int y)
        {
            X = x;
            Y = y;
            UpdateRootNodeLayout();
        }

        public void FocusDefault()
        {
            this.focusDefaultWhenAdded = true;
            if (IsAdded)
            {
                this.screenNodeHandle.FocusDefault();
                return;
            }

            this.detachedInputRouter.FocusDefault();
        }

        public void MarkDirty() => RootNode.InvalidateVisual();

        public virtual void Dispose()
        {
            RemovedFromManager();
        }

        protected virtual void OnUpdate()
        {
        }

        protected virtual void OnRemovedFromManager()
        {
        }

        protected virtual void OnKeyDown(KeyCode key)
        {
        }

        protected virtual void OnKeyChar(TextCharacter character)
        {
        }

        private void UpdateRootNodeLayout()
        {
            RootNode.Layout = UiLayoutSpec.Fill();
        }
    }
}
