using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using System;
using System.Collections.Generic;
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
        private readonly UiScreenStack screens;
        private bool disposed;
        private readonly UiRootFocus focus;
        private readonly UiPointerRouter pointers;
        private readonly UiGamepadNavigator gamepad;

        public void NotifyPointerInput()
        {
            this.focus.Selected?.CancelKeyRepeat();
            this.gamepad.ForgetGamepadInput(UiInputMethod.Pointer);
            this.focus.SetFocusVisible(false);
        }

        public void NotifyKeyboardInput()
        {
            this.gamepad.ForgetGamepadInput(UiInputMethod.Keyboard);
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
            if (disposed) return;
            disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(CancelInput);
            cleanup.Run(screens.Clear);
            cleanup.Run(() => Services.TextSession.Select(null));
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
            this.focus = new UiRootFocus(this.roots);
            this.pointers = new UiPointerRouter(this.roots, Services, this.focus, NotifyPointerInput);
            this.focus.Changed += root =>
            {
                this.pointers.LeaveUnless(root);
                if (disposed || this.focus.Selected != root) return;
                var editor = root?.InputRouter.GetValidFocus() as UiTextInputNode;
                if (this.focus.Selected == root) Services.TextSession.Select(editor);
            };
            this.gamepad = new UiGamepadNavigator(this.focus);
            this.screens = new(this.focus, this.pointers);
            RegisterRoot(ScreenRoot);
        }

        public UiRoot ScreenRoot => screens.Root;
        public UiInputRouter ScreenInputRouter => ScreenRoot.InputRouter;
        /// <summary>The selected root, before any fallback. Query GetInputContext for effective routing.</summary>
        public UiRoot? FocusedRoot => this.focus.Selected;

        /// <summary>Inspect focus and modality without selecting a root or starting a text session.</summary>
        public UiInputContext GetInputContext() => this.focus.Snapshot();

        /// <summary>True for routed and blocked touches until release, cancellation or detachment.</summary>
        public bool HasTouchCapture(long touchId) => this.pointers.HasTouchCapture(touchId);

        public bool TryGetTouch(long touchId, out UiTouchState state) => this.pointers.TryGetTouch(touchId, out state);

        public UiRootHandle AddRoot(UiNode rootNode)
        {
            return AddRoot(new UiRoot(rootNode));
        }

        public UiRootHandle AddRoot(UiRoot root)
        {
            RegisterRoot(root);
            return root.Registration;
        }

        public UiScreenNodeHandle AddScreenNode(UiNode rootNode, Action? updating, Action<Rect>? viewportChanged, Action<KeyCode>? keyDownReceived, Action<TextCharacter>? keyCharReceived, Func<bool>? isVisible, Func<bool>? isDisabled, Func<bool>? isMouseVisible)
        {
            BclCompat.ThrowIfDisposed(disposed, this);
            return screens.Add(rootNode, updating, viewportChanged, keyDownReceived, keyCharReceived, isVisible, isDisabled, isMouseVisible);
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
                if (root == ScreenRoot) screens.Update();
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
                if (!root.DrawWithManager || !root.IsVisible || !focus.IsRegistered(root))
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
            BclCompat.ThrowIfDisposed(disposed, this);
            BclCompat.ThrowIfNull(root);
            if (!this.roots.Contains(root))
            {
                if (root.Registration != null || root.RootNode.Parent != null || root.RootNode.RegisteredRoot != null)
                    throw new InvalidOperationException("The UI root is already attached.");
                root.Registration = new UiRootHandle(this, root);
                root.RootNode.RegisteredRoot = root;
                root.RootNode.RootServices = Services;
                root.InputRouter.IsActiveRoot = () => this.focus.InputRoot == root;
                root.InputRouter.RequestTextFocus = () =>
                {
                    this.focus.Select(root);
                    return this.focus.Selected == root && this.focus.IsRegistered(root);
                };
                root.InputRouter.SetFocusVisible(false);
                root.DrawGamepadHints = g => DrawGamepadHints(g, root);
                this.roots.Add(root);
                if (root.InputRouter.FocusedNode is UiTextInputNode) this.focus.Select(root);
            }
        }

        public void UnregisterRoot(UiRoot? root)
        {
            if (root == null || !this.roots.Remove(root)) return;

            // Remove ownership before delivering cancellation, which may itself close a root.
            root.Registration.Detach();
            root.Registration = null;
            root.RootNode.RegisteredRoot = null;
            root.InputRouter.IsActiveRoot = null;
            root.InputRouter.RequestTextFocus = null;
            root.DrawGamepadHints = null;
            root.CancelKeyRepeat();
            this.pointers.Detach(root);
            this.focus.Detach(root);
            if (root.RootNode.RegisteredRoot != null) return;
            root.InputRouter.CancelInput();
            if (root.RootNode.RegisteredRoot != null) return;
            root.InputRouter.SetFocus(null);
            if (root.RootNode.RegisteredRoot != null) return;
            root.ResetKeyboardAvoidance();
            if (root.RootNode.RegisteredRoot != null) return;
            root.RootNode.RootServices = null;
            root.RootNode.OnUnreachable();
        }

        public void BringRootToFront(UiRoot? root)
        {
            if (root == null || !this.roots.Remove(root))
            {
                return;
            }

            this.roots.Add(root);
        }

        public void SetFocusedRoot(UiRoot root)
        {
            this.focus.Select(this.focus.IsRegistered(root) ? root : null);
        }

        public void RestoreFocus() => this.focus.Restore();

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

        public UiTextInputNode? GetFocusedTextInput() => GetInputContext().TextInput;

        /// <summary>Tests the active native editor in manager logical coordinates, respecting covering roots.</summary>
        public bool HitTestFocusedTextInput(float x, float y) =>
            pointers.HitTest(x, y) is UiTextInputNode editor && editor == GetFocusedTextInput() &&
            editor.ActiveTextInput is { Enabled: true };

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
        public bool HandleTouchBegan(Touch touch, bool inside) => this.pointers.HandleTouchBegan(touch, inside);
        public bool HandleTouchMoved(Touch touch) => this.pointers.HandleTouchMoved(touch);
        public bool HandleTouchEnded(Touch touch) => this.pointers.HandleTouchEnded(touch);
        public void HandleTouchCanceled(Touch touch) => this.pointers.HandleTouchCanceled(touch);
        public void HandleTouchesCanceled() => this.pointers.HandleTouchesCanceled();

        public bool HasGamepadContext => GetInputContext().Page != null;
        public bool HasModalInputScope => GetInputContext().Modal != null;
        public UiInputMethod LastInputMethod => this.gamepad.LastInputMethod;
        public bool IsGamepadInputActive => this.gamepad.IsGamepadInputActive;
        public bool IsNavigationRepeat => this.gamepad.IsNavigationRepeat;
        public bool IsGamepadScopeActive(UiNode? node) => node != null && GetInputContext().ActiveScope == node;
        public void RememberGamepadInput(InputGamePadState state) => this.gamepad.RememberGamepadInput(state);
        public void ForgetGamepadInput() => this.gamepad.ForgetGamepadInput();
        public void RefreshGamepadFocus() => this.gamepad.RefreshGamepadFocus();
        public void ResetGamepadInput() => this.gamepad.ResetGamepadInput();
        public void HandleGamepadState(InputGamePadState state, double timeSeconds)
        {
            if (state.IsKeyboard && GetFocusedTextInput() != null)
            {
                NotifyKeyboardInput();
                return;
            }
            this.gamepad.HandleGamepadState(Services.NavigationState(state), timeSeconds);
        }

        public bool HandleKeyDown(KeyCode key)
        {
            NotifyKeyboardInput();
            UiRoot root = this.focus.GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            if (root == ScreenRoot && root.InputRouter.Modal == null && root.InputRouter.GetValidFocus() is not UiTextInputNode)
            {
                var registration = screens.Focused;
                registration?.KeyDownReceived?.Invoke(key);
                if (registration != screens.Focused) return true;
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

            if (root == ScreenRoot && root.InputRouter.Modal == null && root.InputRouter.GetValidFocus() is not UiTextInputNode)
            {
                var registration = screens.Focused;
                registration?.KeyCharReceived?.Invoke(character);
                if (registration != screens.Focused) return true;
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
    }
}
