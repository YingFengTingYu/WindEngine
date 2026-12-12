using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using System;
using System.Collections.Generic;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;

namespace WindEngine.UI.Core
{
    public sealed partial class UiManager : IDisposable
    {
        private readonly List<UiRoot> roots = new();
        private readonly UiPanelNode screenLayer;
        private readonly List<ScreenNodeRegistration> screenNodeRegistrations = new();
        private readonly UiRoot screenRoot;
        private readonly UiRootFocus focus;
        private readonly UiPointerRouter pointers;
        private readonly UiGamepadNavigator gamepad;

        internal void NotifyPointerInput()
        {
            this.focus.Selected?.CancelKeyRepeat();
            ForgetGamepadInput();
            this.focus.SetFocusVisible(false);
        }

        internal void NotifyKeyboardInput()
        {
            ForgetGamepadInput();
            this.focus.SetFocusVisible(true);
        }

        internal void CancelMouseInput() => this.pointers.CancelMouseInput();

        public void CancelInput()
        {
            this.pointers.Clear();
            ForgetGamepadInput();
            GetFocusedTextInput()?.CancelPendingInput();
            foreach (UiRoot root in this.roots.ToArray())
            {
                root.CancelKeyRepeat();
                root.InputRouter.CancelInput();
            }
        }

        public void Dispose()
        {
            DisposalBatch cleanup = new();
            cleanup.Run(CancelInput);
            foreach (UiRoot root in this.roots.ToArray())
            {
                cleanup.Run(() => UnregisterRoot(root));
            }

            Services.Localization.Changed -= InvalidateLocalizedLayout;
            cleanup.ThrowIfFailed("UI cleanup failed.");
        }

        public UiServices Services { get; }

        public UiManager(UiServices services)
        {
            Services = services ?? throw new ArgumentNullException(nameof(services));
            Services.Localization.Changed += InvalidateLocalizedLayout;
            this.screenLayer = new UiPanelNode
            {
                DebugName = "UiScreenLayer",
                Layout = UiLayoutSpec.Fill(),
                HitTestMode = UiHitTestMode.ChildrenOnly
            };
            this.screenRoot = new UiRoot(this.screenLayer)
            {
                BlocksPointerInput = false,
                DrawWithManager = true,
                UpdateWithManager = true
            };
            this.screenRoot.InputRouter.PageProvider = () => GetFocusedScreenRegistration()?.RootNode;
            this.focus = new UiRootFocus(this.roots);
            this.pointers = new UiPointerRouter(this.roots, Services, this.focus, NotifyPointerInput);
            this.focus.Changed += this.pointers.LeaveUnless;
            this.gamepad = new UiGamepadNavigator(this.focus);
            RegisterRoot(this.screenRoot);
        }

        public UiRoot ScreenRoot => this.screenRoot;
        public UiInputRouter ScreenInputRouter => this.screenRoot.InputRouter;
        internal UiRoot FocusedRoot => this.focus.Selected;

        internal bool HasTouchCapture(long touchId) => this.pointers.HasTouchCapture(touchId);

        public UiRootHandle AddRoot(UiNode rootNode)
        {
            return AddRoot(new UiRoot(rootNode));
        }

        public UiRootHandle AddRoot(UiRoot root)
        {
            RegisterRoot(root);
            return new UiRootHandle(this, root);
        }

        public UiScreenNodeHandle AddScreenNode(UiNode rootNode, Action updating, Action<Rect> viewportChanged, Action<KeyCode> keyDownReceived, Action<TextCharacter> keyCharReceived, Func<bool> isVisible, Func<bool> isDisabled, Func<bool> isMouseVisible)
        {
            if (rootNode == null)
            {
                throw new ArgumentNullException(nameof(rootNode));
            }

            RemoveScreenNode(rootNode);
            this.screenLayer.AddChild(rootNode);
            ScreenNodeRegistration registration = new(rootNode, updating, viewportChanged, keyDownReceived, keyCharReceived, isVisible, isDisabled, isMouseVisible);
            this.screenNodeRegistrations.Add(registration);
            UpdateScreenRegistrationState(registration);
            UpdateScreenRootPointerBlocking();
            return new UiScreenNodeHandle(this, rootNode);
        }

        internal bool UpdateSafeArea(UiRect? safeArea)
        {
            if (Services.SafeAreaConstraint == safeArea) return false;
            Services.SafeAreaConstraint = safeArea;
            foreach (UiRoot root in this.roots)
                root.RootNode.InvalidateSubtree(UiInvalidation.Measure);
            return true;
        }

        internal void RefreshScreenViewports()
        {
            foreach (UiRoot root in this.roots.ToArray())
                root.UpdateViewportFromScreen();
        }

        private void InvalidateLocalizedLayout()
        {
            foreach (UiRoot root in this.roots)
            {
                root.RootNode.InvalidateSubtree(UiInvalidation.Measure);
            }

            var (scope, focus) = GetAccessibilityFocus();
            (focus ?? scope)?.NotifyAccessibilityChanged();
        }

        public void Update()
        {
            Services.UpdateCount++;
            Update(true);
        }

        internal void Update(bool refreshGamepadFocus)
        {
            UiRoot inputRoot = this.focus.GetFocusedRoot();
            UiNode inputScope = inputRoot?.InputRouter.ActiveScope;
            List<UiRoot> snapshot = new(this.roots);
            foreach (UiRoot root in snapshot)
            {
                if (root != inputRoot || inputScope == null || !inputScope.ContainsNode(root.InputRouter.FocusedNode))
                {
                    root.CancelKeyRepeat();
                }

                if (!root.UpdateWithManager || !this.focus.IsActiveRoot(root)) continue;
                root.Update();
                if (root == this.screenRoot)
                {
                    UpdateScreenRegistrations();
                    UpdateScreenControllers();
                }
            }

            if (refreshGamepadFocus)
            {
                RefreshGamepadFocus();
            }
        }

        public void Draw(DrawingContext g)
        {
            List<UiRoot> snapshot = new(this.roots);
            foreach (UiRoot root in snapshot)
            {
                if (!root.DrawWithManager || !root.IsVisible)
                {
                    continue;
                }

                FPoint rootPosition = root.GetAbsPos();
                using var scope = g.Borrow();
                DrawingContext rootGraphics = scope.Graphics;
                rootGraphics.Translate((int)rootPosition.X, (int)rootPosition.Y);
                root.Draw(rootGraphics);
            }
        }

        public void RegisterRoot(UiRoot root)
        {
            if (root != null && !this.roots.Contains(root))
            {
                root.RootNode.RootServices = Services;
                root.InputRouter.SetFocusVisible(false);
                root.DrawGamepadHints = g => DrawGamepadHints(g, root);
                this.roots.Add(root);
            }
        }

        public void UnregisterRoot(UiRoot root)
        {
            if (root == null || !this.roots.Remove(root)) return;

            // Remove ownership before delivering cancellation, which may itself close a root.
            this.pointers.Detach(root);
            this.focus.Detach(root);
            root.DrawGamepadHints = null;
            root.CancelKeyRepeat();
            root.InputRouter.CancelInput();
            root.InputRouter.SetFocus(null);
            root.RootNode.OnUnreachable();
        }

        public void BringRootToFront(UiRoot root)
        {
            if (root == null || !this.roots.Remove(root))
            {
                return;
            }

            this.roots.Add(root);
        }

        internal void RemoveScreenNode(UiNode rootNode)
        {
            int index = this.screenNodeRegistrations.FindIndex(registration => registration.RootNode == rootNode);
            if (index < 0)
            {
                return;
            }

            this.screenNodeRegistrations.RemoveAt(index);
            if (rootNode.ContainsNode(this.screenRoot.InputRouter.FocusedNode))
            {
                this.screenRoot.InputRouter.SetFocus(null);
            }

            this.pointers.Detach(this.screenRoot);
            this.screenRoot.CancelKeyRepeat();
            this.screenRoot.InputRouter.CancelInput();
            this.screenLayer.RemoveChild(rootNode);
            UpdateScreenRootPointerBlocking();
            if (this.screenNodeRegistrations.Count == 0 && this.focus.Selected == this.screenRoot)
            {
                this.focus.Select(null);
            }
        }

        internal void BringScreenNodeToFront(UiNode rootNode)
        {
            int index = this.screenNodeRegistrations.FindIndex(registration => registration.RootNode == rootNode);
            if (index < 0)
            {
                return;
            }

            ScreenNodeRegistration registration = this.screenNodeRegistrations[index];
            this.screenNodeRegistrations.RemoveAt(index);
            this.screenNodeRegistrations.Add(registration);
            this.screenLayer.SetChildIndex(rootNode, this.screenLayer.Children.Count - 1);
        }

        internal void FocusScreenNodeDefault(UiNode rootNode)
        {
            if (!this.screenLayer.ContainsNode(rootNode))
            {
                return;
            }

            this.focus.Select(this.screenRoot);
            if (!this.screenRoot.InputRouter.FocusDefault(rootNode))
            {
                this.screenRoot.InputRouter.SetFocus(null);
            }
        }

        internal void SetScreenDebugDrawEnabled(bool enabled)
        {
            this.screenRoot.DebugDrawEnabled = enabled;
        }

        internal void SetScreenDebugFont(Font font)
        {
            this.screenRoot.DebugFont = font;
        }

        public void SetFocusedRoot(UiRoot root)
        {
            this.focus.Select(this.focus.IsRegistered(root) ? root : null);
        }

        internal void RestoreFocus() => this.focus.Restore();

        public void ClearFocusedRoot()
        {
            this.focus.Select(null);
        }

        public void ClearFocusedRoot(UiRoot root)
        {
            if (this.focus.Selected == root)
            {
                this.focus.Select(null);
            }
        }

        internal bool HasFocusedTextInput => this.focus.GetFocusedRoot()?.InputRouter.FocusedNode is UiTextInputNode;

        internal (UiNode Scope, UiNode Focus) GetAccessibilityFocus()
        {
            UiRoot root = this.focus.GetFocusedRoot();
            UiNode scope = root?.InputRouter.ActiveScope;
            UiNode focus = root?.InputRouter.FocusedNode;
            return (scope, scope != null && focus != null && scope.ContainsNode(focus) ? focus : null);
        }

        internal UiTextInputNode GetFocusedTextInput()
        {
            return this.focus.GetFocusedRoot()?.InputRouter.FocusedNode as UiTextInputNode;
        }

        public bool HandleMouseDown(int x, int y, int clickCount) => HandleMouseDown((float)x, y, clickCount);
        internal bool HandleMouseDown(float x, float y, int clickCount, bool? inside = null) => this.pointers.HandleMouseDown(x, y, clickCount, inside);
        public bool HandleMouseMove(int x, int y) => HandleMouseMove((float)x, y);
        internal bool HandleMouseMove(float x, float y, bool? inside = null) => this.pointers.HandleMouseMove(x, y, inside);
        public bool HandleMouseUp(int x, int y, int clickCount) => HandleMouseUp((float)x, y, clickCount);
        internal bool HandleMouseUp(float x, float y, int clickCount, bool? inside = null) => this.pointers.HandleMouseUp(x, y, clickCount, inside);
        public bool HandleMouseWheel(int delta, int x, int y) => HandleMouseWheel(delta, 0, x, y);
        public bool HandleMouseWheel(int delta, int horizontalDelta, int x, int y) => HandleMouseWheel(delta, horizontalDelta, (float)x, y);
        internal bool HandleMouseWheel(int delta, int horizontalDelta, float x, float y, bool? inside = null) => this.pointers.HandleMouseWheel(delta, horizontalDelta, x, y, inside);
        public bool HandleTouchBegan(Touch touch) => this.pointers.HandleTouchBegan(touch);
        internal bool HandleTouchBegan(Touch touch, bool inside) => this.pointers.HandleTouchBegan(touch, inside);
        public bool HandleTouchMoved(Touch touch) => this.pointers.HandleTouchMoved(touch);
        public bool HandleTouchEnded(Touch touch) => this.pointers.HandleTouchEnded(touch);
        public void HandleTouchCanceled(Touch touch) => this.pointers.HandleTouchCanceled(touch);
        public void HandleTouchesCanceled() => this.pointers.HandleTouchesCanceled();

        internal bool HasGamepadContext => this.focus.GetFocusedRoot()?.InputRouter.Page != null;
        internal bool HasModalInputScope
        {
            get
            {
                var page = this.focus.GetFocusedRoot()?.InputRouter.Page;
                return page is UiDialogNode || UiInputScope.FindModal(page) != null;
            }
        }

        internal bool IsGamepadInputActive => this.gamepad.IsGamepadInputActive;
        internal bool IsNavigationRepeat => this.gamepad.IsNavigationRepeat;
        internal bool IsGamepadScopeActive(UiNode node) => this.focus.GetFocusedRoot()?.InputRouter.ActiveScope == node;
        internal void RememberGamepadInput(InputGamePadState state) => this.gamepad.RememberGamepadInput(state);
        internal void ForgetGamepadInput() => this.gamepad.ForgetGamepadInput();
        internal void RefreshGamepadFocus() => this.gamepad.RefreshGamepadFocus();
        public void ResetGamepadInput() => this.gamepad.ResetGamepadInput();
        public void HandleGamepadState(InputGamePadState state, double timeSeconds) => this.gamepad.HandleGamepadState(state, timeSeconds);

        public bool HandleKeyDown(KeyCode key)
        {
            NotifyKeyboardInput();
            UiRoot root = this.focus.GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            if (root == this.screenRoot && root.InputRouter.GetValidFocus() is not UiTextInputNode)
            {
                var registration = GetFocusedScreenRegistration();
                registration?.KeyDownReceived?.Invoke(key);
                if (registration != GetFocusedScreenRegistration()) return true;
            }

            if (root != this.focus.Selected) return true;
            bool handled = root.KeyDown(key);
            return handled || !this.focus.IsRegistered(root) || root.BlocksPointerInput;
        }

        public bool HandleKeyUp(KeyCode key)
        {
            NotifyKeyboardInput();
            UiRoot root = this.focus.GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            root.KeyUp(key);
            return true;
        }

        public bool HandleKeyChar(TextCharacter character)
        {
            NotifyKeyboardInput();
            UiRoot root = this.focus.GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            if (root == this.screenRoot && root.InputRouter.GetValidFocus() is not UiTextInputNode)
            {
                var registration = GetFocusedScreenRegistration();
                registration?.KeyCharReceived?.Invoke(character);
                if (registration != GetFocusedScreenRegistration()) return true;
            }

            if (root == this.focus.Selected) root.KeyChar(character);
            return true;
        }

        public bool HandleBackButtonPress()
        {
            UiRoot root = this.focus.GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            this.focus.SetFocusVisible(true);
            return root.BackButtonPress();
        }

        private void UpdateScreenRegistrations()
        {
            foreach (ScreenNodeRegistration registration in this.screenNodeRegistrations)
            {
                UpdateScreenRegistrationState(registration);
            }

            UpdateScreenRootPointerBlocking();
        }

        private void UpdateScreenControllers()
        {
            List<ScreenNodeRegistration> snapshot = new(this.screenNodeRegistrations);
            foreach (ScreenNodeRegistration registration in snapshot)
            {
                if (this.screenNodeRegistrations.Contains(registration) && registration.IsActive)
                {
                    registration.Updating?.Invoke();
                }
            }
        }

        private void UpdateScreenRegistrationState(ScreenNodeRegistration registration)
        {
            bool visible = registration.IsVisible();
            bool disabled = registration.IsDisabled();
            registration.RootNode.Visible = visible;
            registration.RootNode.Enabled = !disabled;
            registration.RootNode.HitTestVisible = visible && !disabled && registration.IsMouseVisible();
            registration.IsActive = visible && !disabled;
            if (registration.IsActive)
            {
                registration.UpdateViewport(this.screenRoot.WidgetBounds);
            }
        }

        private void UpdateScreenRootPointerBlocking()
        {
            bool blocksPointerInput = false;
            foreach (ScreenNodeRegistration registration in this.screenNodeRegistrations)
            {
                if (registration.IsActive && registration.IsMouseVisible())
                {
                    blocksPointerInput = true;
                    break;
                }
            }

            this.screenRoot.BlocksPointerInput = blocksPointerInput;
        }

        private ScreenNodeRegistration GetFocusedScreenRegistration()
        {
            UiNode focusedNode = this.screenRoot.InputRouter.FocusedNode;
            if (focusedNode != null)
            {
                for (int i = this.screenNodeRegistrations.Count - 1; i >= 0; i--)
                {
                    ScreenNodeRegistration registration = this.screenNodeRegistrations[i];
                    if (registration.IsActive && registration.RootNode.Visible && registration.RootNode.Enabled && registration.RootNode.ContainsNode(focusedNode))
                    {
                        return registration;
                    }
                }
            }

            for (int i = this.screenNodeRegistrations.Count - 1; i >= 0; i--)
            {
                ScreenNodeRegistration registration = this.screenNodeRegistrations[i];
                if (registration.IsActive && registration.RootNode.Visible && registration.RootNode.Enabled)
                {
                    return registration;
                }
            }

            return null;
        }

        private sealed class ScreenNodeRegistration
        {
            private static readonly Action defaultUpdating = () =>
            {
            };
            private static readonly Action<Rect> defaultViewportChanged = _ =>
            {
            };
            private static readonly Action<KeyCode> defaultKeyDownReceived = _ =>
            {
            };
            private static readonly Action<TextCharacter> defaultKeyCharReceived = _ =>
            {
            };
            private static readonly Func<bool> defaultIsVisible = () => true;
            private static readonly Func<bool> defaultIsDisabled = () => false;
            private static readonly Func<bool> defaultIsMouseVisible = () => true;
            public ScreenNodeRegistration(UiNode rootNode, Action updating, Action<Rect> viewportChanged, Action<KeyCode> keyDownReceived, Action<TextCharacter> keyCharReceived, Func<bool> isVisible, Func<bool> isDisabled, Func<bool> isMouseVisible)
            {
                RootNode = rootNode;
                Updating = updating ?? defaultUpdating;
                ViewportChanged = viewportChanged ?? defaultViewportChanged;
                KeyDownReceived = keyDownReceived ?? defaultKeyDownReceived;
                KeyCharReceived = keyCharReceived ?? defaultKeyCharReceived;
                IsVisible = isVisible ?? defaultIsVisible;
                IsDisabled = isDisabled ?? defaultIsDisabled;
                IsMouseVisible = isMouseVisible ?? defaultIsMouseVisible;
            }

            public UiNode RootNode { get; }
            public Action Updating { get; }
            public Action<Rect> ViewportChanged { get; }
            public Action<KeyCode> KeyDownReceived { get; }
            public Action<TextCharacter> KeyCharReceived { get; }
            public Func<bool> IsVisible { get; }
            public Func<bool> IsDisabled { get; }
            public Func<bool> IsMouseVisible { get; }
            public bool IsActive { get; set; }
            private Rect ViewportBounds { get; set; }
            private bool HasViewportBounds { get; set; }

            public void UpdateViewport(Rect viewportBounds)
            {
                if (HasViewportBounds && ViewportBounds == viewportBounds)
                {
                    return;
                }

                ViewportBounds = viewportBounds;
                HasViewportBounds = true;
                ViewportChanged(viewportBounds);
            }
        }
    }
}
