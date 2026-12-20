using WindEngine.Input;
using System;
using WindEngine.Fonts;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;

namespace WindEngine.UI.Overlays
{
    public abstract class UiDialogController : IUiDialog
    {
        private readonly UiRoot uiRoot;
        private UiRootHandle uiRootHandle;
        private float pendingMoveX;
        private float pendingMoveY;
        private bool keepInsideScreenBounds;
        protected UiDialogController(string dialogId, bool isModal, UiNode rootNode)
        {
            DialogId = dialogId;
            IsModal = isModal;
            this.uiRoot = new UiRoot(rootNode)
            {
                AutoUpdateViewportFromScreen = false,
                BlocksPointerInput = isModal,
                DrawWithManager = true,
                UpdateWithManager = true
            };
            this.uiRoot.BindHost(GetAbsPos, () => Visible, () => Disabled, () => true);
            this.uiRoot.Updating += UpdateController;
            this.uiRoot.KeyDownReceived += OnKeyDown;
        }

        public string DialogId { get; }
        public bool IsModal { get; }
        public UiRoot UiRoot => this.uiRoot;
        public UiNode RootNode => this.uiRoot.RootNode;
        public UiInputRouter InputRouter => this.uiRoot.InputRouter;
        public bool Visible { get; set; } = true;
        public bool Disabled { get; set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public Rect FullRect { get; protected set; }
        public bool IsAdded => this.uiRootHandle != null;
        public bool DebugDrawEnabled { get => this.uiRoot.DebugDrawEnabled; set => this.uiRoot.DebugDrawEnabled = value; }
        public Font? DebugFont { get => this.uiRoot.DebugFont; set => this.uiRoot.DebugFont = value; }
        protected UiRoot UiHost => this.uiRoot;

        public void AddedToManager(UiManager manager)
        {
            this.uiRootHandle?.Dispose();
            this.uiRootHandle = manager.AddRoot(this.uiRoot);
            this.uiRootHandle.BringToFront();
        }

        public void RemovedFromManager()
        {
            bool wasAdded = this.uiRootHandle != null;
            this.uiRootHandle?.Dispose();
            this.uiRootHandle = null;
            if (wasAdded)
            {
                OnRemovedFromManager();
            }
        }

        public void Resize(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = Math.Max(0, width);
            Height = Math.Max(0, height);
            FullRect = new Rect(0, 0, Width, Height);
            this.uiRoot.UpdateViewport(Width, Height);
        }

        public void Move(int x, int y)
        {
            X = x;
            Y = y;
        }

        public void FocusDefault()
        {
            if (this.uiRootHandle != null)
            {
                this.uiRootHandle.FocusDefault();
                return;
            }

            this.uiRoot.FocusDefault();
        }

        public void MarkDirty()
        {
        }

        protected void AttachDialogNode(UiDialogNode? dialogNode)
        {
            if (dialogNode == null)
            {
                return;
            }

            this.keepInsideScreenBounds = true;
            dialogNode.DragDeltaRequested = MoveBy;
            KeepInsideScreenBounds();
        }

        protected UiPoint MoveBy(UiPoint delta)
        {
            this.pendingMoveX += delta.X;
            this.pendingMoveY += delta.Y;
            int moveX = (int)Math.Round(this.pendingMoveX);
            int moveY = (int)Math.Round(this.pendingMoveY);
            if (moveX == 0 && moveY == 0)
            {
                return UiPoint.Zero;
            }

            this.pendingMoveX -= moveX;
            this.pendingMoveY -= moveY;
            int oldX = X;
            int oldY = Y;
            Move(ClampX(X + moveX), ClampY(Y + moveY));
            return new UiPoint(X - oldX, Y - oldY);
        }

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

        private FPoint GetAbsPos()
        {
            return new FPoint(X, Y);
        }

        private int ClampX(int x)
        {
            if (!UiViewport.TryGetCurrentScreenBounds(this.uiRoot.Services, out UiRect screenBounds))
            {
                return x;
            }

            return ClampCoordinate(x, screenBounds.Left, screenBounds.Right - Width);
        }

        private int ClampY(int y)
        {
            if (!UiViewport.TryGetCurrentScreenBounds(this.uiRoot.Services, out UiRect screenBounds))
            {
                return y;
            }

            return ClampCoordinate(y, screenBounds.Top, screenBounds.Bottom - Height);
        }

        private void UpdateController()
        {
            OnUpdate();
            KeepInsideScreenBounds();
        }

        private void KeepInsideScreenBounds()
        {
            if (!this.keepInsideScreenBounds || Width <= 0 || Height <= 0 || !UiViewport.TryGetCurrentScreenBounds(this.uiRoot.Services, out UiRect screenBounds))
            {
                return;
            }

            int clampedX = ClampCoordinate(X, screenBounds.Left, screenBounds.Right - Width);
            int clampedY = ClampCoordinate(Y, screenBounds.Top, screenBounds.Bottom - Height);
            if (clampedX != X || clampedY != Y)
            {
                Move(clampedX, clampedY);
            }
        }

        private static int ClampCoordinate(int value, float min, float max)
        {
            int minValue = (int)Math.Ceiling(min);
            int maxValue = (int)Math.Floor(max);
            if (maxValue < minValue)
            {
                return minValue;
            }

            return Math.Clamp(value, minValue, maxValue);
        }
    }
}
