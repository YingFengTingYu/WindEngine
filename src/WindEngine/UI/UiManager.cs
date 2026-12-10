using System;
using System.Collections.Generic;

namespace WindEngine.UI
{
    public sealed partial class UiManager : IDisposable
    {
        private readonly List<UiRoot> roots = new();
        private readonly UiPanelNode screenLayer;
        private readonly List<ScreenNodeRegistration> screenNodeRegistrations = new();
        private readonly Dictionary<long, UiRoot> touchCaptures = new();
        private readonly UiRoot screenRoot;
        private readonly UiGamepadInput gamepadInput = new();
        private UiRoot focusedRoot;
        private UiRoot hoverRoot;
        private int capturedMouseButton;
        private UiRoot mouseCapture;
        private bool focusVisible = false;
        // 输入偏好属于管理器，不能随页面或按下沿状态一起重置。
        internal bool IsGamepadInputActive { get; private set; }

        internal void RememberGamepadInput(InputGamePadState state)
        {
            this.focusedRoot?.StopNavigationRepeat();
            IsGamepadInputActive = true;
            this.gamepadHintType = state.DisplayType;
            this.gamepadHintKeyboard = state.IsKeyboard;
        }

        internal void ForgetGamepadInput()
        {
            IsGamepadInputActive = false;
            ResetGamepadInput();
        }

        internal void NotifyPointerInput()
        {
            this.focusedRoot?.StopNavigationRepeat();
            SetFocusVisible(false);
        }

        internal void NotifyKeyboardInput()
        {
            ForgetGamepadInput();
            SetFocusVisible(true);
        }

        internal void CancelMouseInput()
        {
            UiRoot captured = this.mouseCapture;
            this.mouseCapture = null;
            captured?.InputRouter.CancelAllPointers(UiPointerKind.Mouse);
            this.hoverRoot?.MouseLeave();
            this.hoverRoot = null;
        }

        public void CancelInput()
        {
            foreach (UiRoot root in this.roots)
            {
                foreach (UiPointerKind kind in Enum.GetValues<UiPointerKind>())
                {
                    root.InputRouter.CancelAllPointers(kind);
                }

                root.StopNavigationRepeat();
            }

            this.mouseCapture = null;
            this.hoverRoot?.MouseLeave();
            this.hoverRoot = null;
            HandleTouchesCanceled();
            ResetGamepadInput();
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
            RegisterRoot(this.screenRoot);
        }

        public UiRoot ScreenRoot => this.screenRoot;
        public UiInputRouter ScreenInputRouter => this.screenRoot.InputRouter;
        internal UiRoot FocusedRoot => this.focusedRoot;

        internal bool HasTouchCapture(long touchId)
        {
            return this.touchCaptures.ContainsKey(touchId);
        }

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
                root.RootNode.InvalidateMeasure();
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
                root.RootNode.InvalidateMeasure();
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
            UiRoot inputRoot = GetFocusedRoot();
            UiNode inputScope = GetGamepadScope(inputRoot);
            List<UiRoot> snapshot = new(this.roots);
            foreach (UiRoot root in snapshot)
            {
                if (root != inputRoot || inputScope == null || !inputScope.ContainsNode(root.InputRouter.FocusedNode))
                {
                    root.StopNavigationRepeat();
                }

                if (root == this.screenRoot)
                {
                    if (!root.UpdateWithManager || !IsActiveRoot(root))
                    {
                        continue;
                    }

                    root.Update();
                    UpdateScreenRegistrations();
                    UpdateScreenControllers();
                    continue;
                }

                if (!root.UpdateWithManager || !IsActiveRoot(root))
                {
                    continue;
                }

                root.Update();
            }

            if (refreshGamepadFocus)
            {
                RefreshGamepadFocus();
            }
        }

        public void Draw(Graphics g)
        {
            List<UiRoot> snapshot = new(this.roots);
            foreach (UiRoot root in snapshot)
            {
                if (!root.DrawWithManager || !root.IsVisible)
                {
                    continue;
                }

                FPoint rootPosition = root.GetAbsPos();
                Graphics rootGraphics = Graphics.GetNew(g);
                rootGraphics.Translate((int)rootPosition.X, (int)rootPosition.Y);
                root.Draw(rootGraphics);
                rootGraphics.PrepareForReuse();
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
            if (root == null)
            {
                return;
            }

            root.InputRouter.SetFocus(null);
            bool wasFocusedRoot = this.focusedRoot == root;
            bool wasRegistered = this.roots.Remove(root);
            if (this.hoverRoot == root)
            {
                root.MouseLeave();
                this.hoverRoot = null;
            }

            if (this.mouseCapture == root)
            {
                this.mouseCapture = null;
            }

            List<long> capturedTouchesToRemove = null;
            foreach (KeyValuePair<long, UiRoot> capture in this.touchCaptures)
            {
                if (capture.Value != root)
                {
                    continue;
                }

                capturedTouchesToRemove ??= new List<long>();
                capturedTouchesToRemove.Add(capture.Key);
            }

            if (capturedTouchesToRemove != null)
            {
                foreach (long touchId in capturedTouchesToRemove)
                {
                    this.touchCaptures.Remove(touchId);
                }
            }

            if (wasRegistered)
            {
                root.DrawGamepadHints = null;
                root.RootNode.OnUnreachable();
            }

            if (wasFocusedRoot)
            {
                ChangeFocusedRoot(GetFallbackFocusedRoot());
            }
            else
            {
                UpdateFocusVisibility();
            }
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

            if (this.screenRoot.InputRouter.FocusedNode != null && rootNode.ContainsNode(this.screenRoot.InputRouter.FocusedNode))
            {
                this.screenRoot.InputRouter.SetFocus(null);
            }

            this.screenRoot.InputRouter.CancelAllPointers(UiPointerKind.Mouse);
            this.screenRoot.InputRouter.CancelAllPointers(UiPointerKind.Touch);
            this.screenNodeRegistrations.RemoveAt(index);
            this.screenLayer.RemoveChild(rootNode);
            UpdateScreenRootPointerBlocking();
            if (this.screenNodeRegistrations.Count == 0 && this.focusedRoot == this.screenRoot)
            {
                ChangeFocusedRoot(null);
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

            ChangeFocusedRoot(this.screenRoot);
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
            ChangeFocusedRoot(IsRegistered(root) ? root : null);
        }

        internal void RestoreFocus()
        {
            UiRoot root = GetFocusedRoot();
            UiNode scope = root == this.screenRoot ? GetFocusedScreenRegistration()?.RootNode : root?.RootNode;
            if (scope == null)
            {
                return;
            }

            UiInputRouter router = root.InputRouter;
            // 对话框只暂时接管输入；返回时保留原控件，失效后才选择默认项。
            if (!router.CanFocus(router.FocusedNode) || !scope.ContainsNode(router.FocusedNode))
            {
                router.SetFocus(null);
                router.FocusDefault(scope);
            }
        }

        public void ClearFocusedRoot()
        {
            ChangeFocusedRoot(null);
        }

        public void ClearFocusedRoot(UiRoot root)
        {
            if (this.focusedRoot == root)
            {
                ChangeFocusedRoot(null);
            }
        }

        internal bool HasFocusedTextInput => GetFocusedRoot()?.InputRouter.FocusedNode is UiTextInputNode;

        internal (UiNode Scope, UiNode Focus) GetAccessibilityFocus()
        {
            UiRoot root = GetFocusedRoot();
            UiNode scope = GetGamepadScope(root);
            UiNode focus = root?.InputRouter.FocusedNode;
            return (scope, scope != null && focus != null && scope.ContainsNode(focus) ? focus : null);
        }

        internal UiTextInputNode GetFocusedTextInput()
        {
            return GetFocusedRoot()?.InputRouter.FocusedNode as UiTextInputNode;
        }

        public bool HandleMouseDown(int x, int y, int clickCount) => HandleMouseDown((float)x, y, clickCount);

        internal bool HandleMouseDown(float x, float y, int clickCount)
        {
            SetFocusVisible(false);
            if (this.mouseCapture != null)
            {
                return false;
            }

            if (!TryGetRootAt(x, y, out UiRoot root, out float localX, out float localY))
            {
                return false;
            }

            if (root == null)
            {
                return true;
            }

            ChangeFocusedRoot(root);
            this.hoverRoot = root;
            this.capturedMouseButton = ButtonNumber(clickCount);
            root.MouseDown(localX, localY, this.capturedMouseButton, ButtonClicks(clickCount));
            this.mouseCapture = root;
            return true;
        }

        public bool HandleMouseMove(int x, int y) => HandleMouseMove((float)x, y);

        internal bool HandleMouseMove(float x, float y)
        {
            SetFocusVisible(false);
            if (this.mouseCapture != null)
            {
                UiPoint position = GetRootPointerOrigin(this.mouseCapture);
                this.mouseCapture.MouseMove(x - position.X, y - position.Y);
                return true;
            }

            if (TryGetRootAt(x, y, out UiRoot root, out float localX, out float localY))
            {
                if (root == null)
                {
                    if (this.hoverRoot != null)
                    {
                        this.hoverRoot.MouseLeave();
                        this.hoverRoot = null;
                    }

                    return true;
                }

                if (this.hoverRoot != root)
                {
                    this.hoverRoot?.MouseLeave();
                    this.hoverRoot = root;
                }

                root.MouseMove(localX, localY);
                return true;
            }

            if (this.hoverRoot != null)
            {
                this.hoverRoot.MouseLeave();
                this.hoverRoot = null;
            }

            return false;
        }

        public bool HandleMouseUp(int x, int y, int clickCount) => HandleMouseUp((float)x, y, clickCount);

        internal bool HandleMouseUp(float x, float y, int clickCount)
        {
            SetFocusVisible(false);
            if (this.mouseCapture == null)
            {
                return TryGetRootAt(x, y, out UiRoot targetRoot, out _, out _) && (targetRoot == null || targetRoot.BlocksPointerInput);
            }

            if (ButtonNumber(clickCount) != this.capturedMouseButton)
            {
                return false;
            }

            UiRoot root = this.mouseCapture;
            this.mouseCapture = null;
            UiPoint position = GetRootPointerOrigin(root);
            root.MouseUp(x - position.X, y - position.Y, this.capturedMouseButton, ButtonClicks(clickCount));
            return true;
        }

        public bool HandleMouseWheel(int delta, int x, int y) => HandleMouseWheel(delta, 0, x, y);

        public bool HandleMouseWheel(int delta, int horizontalDelta, int x, int y) => HandleMouseWheel(delta, horizontalDelta, (float)x, y);

        internal bool HandleMouseWheel(int delta, int horizontalDelta, float x, float y)
        {
            SetFocusVisible(false);
            if (!TryGetRootAt(x, y, out UiRoot root, out float localX, out float localY))
            {
                return false;
            }

            if (root == null)
            {
                return true;
            }

            root.MouseWheelAt(delta, horizontalDelta, localX, localY);
            return true;
        }

        public bool HandleTouchBegan(Touch touch)
        {
            SetFocusVisible(false);
            float x = (float)touch.Location.X, y = (float)touch.Location.Y;
            if (!Services.ScreenScales.UsesExplicitMode)
            {
                x = (int)touch.Location.X;
                y = (int)touch.Location.Y;
            }
            if (!TryGetRootAt(x, y, out UiRoot root, out _, out _))
            {
                return false;
            }

            if (root == null)
            {
                this.touchCaptures[touch.IdEnt] = null;
                return true;
            }

            ChangeFocusedRoot(root);
            root.TouchBegan(ToRootTouch(touch, root));
            this.touchCaptures[touch.IdEnt] = root;
            return true;
        }

        public bool HandleTouchMoved(Touch touch)
        {
            SetFocusVisible(false);
            if (!this.touchCaptures.TryGetValue(touch.IdEnt, out UiRoot root))
            {
                return false;
            }

            if (root == null)
            {
                return true;
            }

            root.TouchMoved(ToRootTouch(touch, root));
            return true;
        }

        public bool HandleTouchEnded(Touch touch)
        {
            SetFocusVisible(false);
            if (!this.touchCaptures.TryGetValue(touch.IdEnt, out UiRoot root))
            {
                return false;
            }

            this.touchCaptures.Remove(touch.IdEnt);
            if (root == null)
            {
                return true;
            }

            root.TouchEnded(ToRootTouch(touch, root));
            return true;
        }

        public void HandleTouchCanceled(Touch touch)
        {
            if (this.touchCaptures.Remove(touch.IdEnt, out UiRoot root) && root != null)
                root.TouchCanceled(ToRootTouch(touch, root));
        }

        public void HandleTouchesCanceled()
        {
            HashSet<UiRoot> rootsToCancel = new();
            foreach (UiRoot root in this.touchCaptures.Values)
            {
                if (root != null)
                {
                    rootsToCancel.Add(root);
                }
            }

            this.touchCaptures.Clear();
            foreach (UiRoot root in rootsToCancel)
            {
                root.TouchesCanceled();
            }
        }

        internal bool HasGamepadContext
        {
            get
            {
                UiRoot root = GetFocusedRoot();
                return root != null && (root != this.screenRoot || GetFocusedScreenRegistration() != null);
            }
        }

        internal bool HasModalInputScope
        {
            get
            {
                UiRoot root = GetFocusedRoot();
                UiNode scope = root == this.screenRoot ? GetFocusedScreenRegistration()?.RootNode : root?.RootNode;
                return scope is UiDialogNode || FindGamepadModalScope(scope) != null;
            }
        }

        public void ResetGamepadInput()
        {
            this.gamepadHintsVisible = false;
            this.gamepadInput.Reset();
        }

        internal bool IsNavigationRepeat { get; private set; }

        internal bool IsGamepadScopeActive(UiNode node) => GetGamepadScope(GetFocusedRoot()) == node;
        private UiNode GetGamepadScope(UiRoot root)
        {
            UiNode scope = root == this.screenRoot ? GetFocusedScreenRegistration()?.RootNode : root?.RootNode;
            scope = FindGamepadModalScope(scope) ?? scope;
            if (scope == null || !scope.Visible || !scope.Enabled)
            {
                return null;
            }

            UiNode focused = root.InputRouter.CanFocus(root.InputRouter.FocusedNode) && scope.ContainsNode(root.InputRouter.FocusedNode) ? root.InputRouter.FocusedNode : null;
            for (UiNode node = focused; node != null && node != scope; node = node.Parent)
            {
                if (node.Navigation.IsFocusScope && node.Navigation.TrapFocus)
                {
                    return node;
                }
            }

            return scope;
        }

        internal void RefreshGamepadFocus()
        {
            if (!IsGamepadInputActive)
            {
                return;
            }

            UiRoot root = GetFocusedRoot();
            UiNode scope = GetGamepadScope(root);
            if (scope == null)
            {
                return;
            }

            UiInputRouter router = root.InputRouter;
            if (!router.CanFocus(router.FocusedNode) || !scope.ContainsNode(router.FocusedNode))
            {
                router.SetFocus(null);
                router.FocusDefault(scope);
            }

            this.gamepadHintsVisible = true;
            SetFocusVisible(true);
        }

        public void HandleGamepadState(InputGamePadState state, double timeSeconds)
        {
            if (!state.IsConnected)
            {
                ForgetGamepadInput();
                return;
            }

            this.gamepadHintType = state.DisplayType;
            UiRoot root = GetFocusedRoot();
            // 同一根中的模态层也属于新的输入上下文，长按不能跨过弹窗。
            UiNode scope = GetGamepadScope(root);
            bool handlesAnalog = scope?.GamepadAnalogRequested != null;
            GamepadCommand? gamepadCommand = this.gamepadInput.UpdateCommand(state, timeSeconds, scope, handlesAnalog);
            bool analogHandled = handlesAnalog && this.gamepadInput.IsReady && scope.GamepadAnalogRequested(state, timeSeconds);
            IsNavigationRepeat = this.gamepadInput.IsRepeat;
            UiScrollViewNode scrollTarget = GetGamepadTarget(scope, scope?.GamepadScrollTarget);
            UiCommand? scrollCommand = this.gamepadInput.UpdateScrollCommand(state, timeSeconds, scrollTarget);
            if (gamepadCommand.HasValue || scrollCommand.HasValue || analogHandled)
            {
                RememberGamepadInput(state);
            }

            // 建立焦点不需要新命令，也不改变等待回中的状态。
            RefreshGamepadFocus();
            if (!gamepadCommand.HasValue && scrollCommand.HasValue)
            {
                UiNode actionTarget = GetGamepadTarget(scope, scope?.GamepadRightStickActionTarget);
                if (actionTarget != null)
                {
                    if (!this.gamepadInput.IsScrollRepeat)
                    {
                        actionTarget.PressAndActivate(root.InputRouter);
                    }
                }
                else
                {
                    scrollTarget.OnCommand(root.InputRouter, scrollCommand.Value);
                }
            }

            UiCommand? command = UiGamepadInput.ToUiCommand(gamepadCommand);
            if (root == null || scope == null || !gamepadCommand.HasValue || (!command.HasValue && scope.GamepadCommandRequested == null))
            {
                return;
            }

            UiInputRouter router = root.InputRouter;
            bool hadFocus = router.CanFocus(router.FocusedNode) && scope.ContainsNode(router.FocusedNode);
            if (!hadFocus)
            {
                router.SetFocus(null);
                router.FocusDefault(scope);
            }

            SetFocusVisible(true);
            if (scope.GamepadCommandRequested?.Invoke(router, gamepadCommand.Value) == true || !command.HasValue)
            {
                return;
            }

            // 无可聚焦节点时仍把返回/翻页交给当前页面，不能掉进屏幕容器的其他页面。
            if (router.FocusedNode == null)
            {
                scope.RouteCommand(router, command.Value);
                return;
            }

            if (gamepadCommand is GamepadCommand.MovePrevious or GamepadCommand.MoveNext &&
                router.FocusedNode.RouteCommand(router, gamepadCommand == GamepadCommand.MovePrevious ? UiCommand.PreviousTab : UiCommand.NextTab))
                return;
            router.HandleCommand(command.Value, scope);
        }

        private static T GetGamepadTarget<T>(UiNode scope, T target)
            where T : UiNode
        {
            for (UiNode node = target; node != null; node = node.Parent)
            {
                if (!node.Visible || !node.Enabled)
                {
                    return null;
                }

                if (node == scope)
                {
                    return target;
                }
            }

            return null;
        }

        private static UiNode FindGamepadModalScope(UiNode node)
        {
            if (node == null || !node.Visible || !node.Enabled)
            {
                return null;
            }

            if (node is UiModalLayerNode { TopModal: { } modal })
            {
                return FindGamepadModalScope(modal) ?? modal;
            }

            for (int i = node.Children.Count - 1; i >= 0; i--)
            {
                UiNode modalScope = FindGamepadModalScope(node.Children[i]);
                if (modalScope != null)
                {
                    return modalScope;
                }
            }

            return null;
        }

        public bool HandleKeyDown(KeyCode key)
        {
            NotifyKeyboardInput();
            UiRoot root = GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            SetFocusVisible(true);
            if (root == this.screenRoot && root.InputRouter.GetValidFocus() is not UiTextInputNode)
            {
                GetFocusedScreenRegistration()?.KeyDownReceived?.Invoke(key);
            }

            bool handled = root.KeyDown(key);
            return handled || !IsRegistered(root) || root.BlocksPointerInput;
        }

        public bool HandleKeyUp(KeyCode key)
        {
            NotifyKeyboardInput();
            UiRoot root = GetFocusedRoot();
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
            UiRoot root = GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            if (root == this.screenRoot && root.InputRouter.GetValidFocus() is not UiTextInputNode)
            {
                GetFocusedScreenRegistration()?.KeyCharReceived?.Invoke(character);
            }

            root.KeyChar(character);
            return true;
        }

        public bool HandleBackButtonPress()
        {
            UiRoot root = GetFocusedRoot();
            if (root == null)
            {
                return false;
            }

            SetFocusVisible(true);
            return root.BackButtonPress();
        }

        private UiRoot GetFocusedRoot()
        {
            if (!IsActiveRoot(this.focusedRoot))
            {
                ChangeFocusedRoot(GetFallbackFocusedRoot());
            }

            return this.focusedRoot;
        }

        private UiRoot GetFallbackFocusedRoot()
        {
            for (int i = this.roots.Count - 1; i >= 0; i--)
            {
                UiRoot root = this.roots[i];
                if (!IsActiveRoot(root))
                {
                    continue;
                }

                if (root != this.screenRoot || GetFocusedScreenRegistration() != null)
                {
                    return root;
                }
            }

            return null;
        }

        private void SetFocusVisible(bool visible)
        {
            if (!visible)
            {
                ForgetGamepadInput();
            }

            this.focusVisible = visible;
            UpdateFocusVisibility();
        }

        private void ChangeFocusedRoot(UiRoot root)
        {
            if (this.focusedRoot != root)
            {
                this.focusedRoot?.StopNavigationRepeat();
            }

            if (this.focusedRoot != root && this.hoverRoot != null && this.hoverRoot != root)
            {
                this.hoverRoot.MouseLeave();
                this.hoverRoot = null;
            }

            this.focusedRoot = root;
            UpdateFocusVisibility();
        }

        private void UpdateFocusVisibility()
        {
            foreach (UiRoot root in this.roots)
            {
                root.InputRouter.SetFocusVisible(this.focusVisible && root == this.focusedRoot);
            }
        }

        private bool TryGetRootAt(float x, float y, out UiRoot root, out float localX, out float localY)
        {
            if (Services.ScreenScales.ClipsToContent && !UiViewport.GetContentBounds(Services.ScreenScales).Contains(new UiPoint(x, y)))
            {
                root = null;
                localX = localY = 0;
                return false;
            }

            for (int i = this.roots.Count - 1; i >= 0; i--)
            {
                UiRoot candidate = this.roots[i];
                if (!IsPointerActiveRoot(candidate))
                {
                    continue;
                }

                UiPoint position = GetRootPointerOrigin(candidate);
                float candidateX = x - position.X;
                float candidateY = y - position.Y;
                if (!candidate.IsPointVisible(candidateX, candidateY))
                {
                    if (candidate.BlocksPointerInput)
                    {
                        root = null;
                        localX = 0;
                        localY = 0;
                        return true;
                    }

                    continue;
                }

                root = candidate;
                localX = candidateX;
                localY = candidateY;
                return true;
            }

            root = null;
            localX = 0;
            localY = 0;
            return false;
        }

        private bool IsRegistered(UiRoot root)
        {
            return root != null && this.roots.Contains(root);
        }

        private bool IsActiveRoot(UiRoot root)
        {
            return IsRegistered(root) && root.IsVisible && !root.IsDisabled;
        }

        private bool IsPointerActiveRoot(UiRoot root)
        {
            return IsActiveRoot(root) && root.IsMouseVisible;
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

        private static int ButtonNumber(int clickCount) => clickCount == 3 ? 2 : clickCount < 0 ? 1 : 0;
        private static int ButtonClicks(int clickCount) => clickCount == 3 ? 1 : Math.Abs(clickCount);

        private UiPoint GetRootPointerOrigin(UiRoot root)
        {
            FPoint position = root.GetAbsPos();
            return Services.ScreenScales.UsesExplicitMode
                ? new UiPoint((float)position.X, (float)position.Y)
                : new UiPoint((int)position.X, (int)position.Y);
        }

        private static Touch ToRootTouch(Touch touch, UiRoot root)
        {
            Touch localTouch = touch;
            FPoint rootPosition = root.GetAbsPos();
            localTouch.Location -= rootPosition;
            localTouch.PreviousLocation -= rootPosition;
            return localTouch;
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
