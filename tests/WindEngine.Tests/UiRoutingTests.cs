using WindEngine.Input;
using WindEngine;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Input;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

internal static class UiRoutingTests
{
    internal static void ModalCommands()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        int background = 0;
        var page = new UiPanelNode { CommandRequested = (_, _) => { background++; return true; } };
        page.KeyDownReceived += (_, _) => background++;
        var first = page.Add(new UiButtonNode());
        var layer = page.Add(new UiModalLayerNode());
        using var front = ui.AddScreenNode(page, null, null, _ => background++, null, null, null, null);
        front.FocusDefault();
        var router = front.InputRouter;
        var dialog = new UiPanelNode();
        var confirm = dialog.Add(new UiButtonNode());
        layer.PushModal(router, dialog);
        var neutral = new InputGamePadState(1, InputGamePadButtons.None, default);
        ui.HandleGamepadState(neutral, 0);
        ui.HandleGamepadState(neutral with { RightTrigger = 1 }, 1);
        Check(ui.HandleKeyDown(KeyCode.Next), "The host received a modal page key.");
        ui.HandleKeyUp(KeyCode.Next);
        Check(router.HandleCommand(UiCommand.PageDown) && background == 0 && router.FocusedNode == confirm,
            "A shortcut escaped from the focused dialog.");

        layer.PushModal(router, new UiPanelNode());
        Check(router.HandleCommand(UiCommand.PageDown) && background == 0, "An empty dialog leaked PageDown.");
        Check(ui.HandleBackButtonPress() && router.FocusedNode == confirm, "Back did not close only the top dialog.");
        Check(ui.HandleKeyDown(KeyCode.Escape) && !layer.HasModal && router.FocusedNode == first && background == 0,
            "Cancel did not restore focus without reaching the page.");

        first.CommandRequested = (_, _) => { layer.PushModal(router, dialog); return false; };
        Check(router.HandleCommand(UiCommand.PageDown) && background == 0 && router.FocusedNode == confirm,
            "A callback opened a dialog but the old command continued to bubble.");
    }

    internal static void TouchIdentity()
    {
        static Touch At(long id, int x) => new() { IdEnt = id, Location = new FPoint(x, 10) };
        var page = new UiPanelNode();
        var left = page.Add(new UiButtonNode());
        var right = page.Add(new UiButtonNode());
        var root = new UiRoot(page);
        root.UpdateViewport(120, 60);
        left.Arrange(new(0, 0, 60, 60));
        right.Arrange(new(60, 0, 60, 60));
        List<UiPointerEvent> a = [], b = [];
        left.PointerEventReceived += (_, e) => a.Add(e);
        right.PointerEventReceived += (_, e) => b.Add(e);
        foreach (long second in new[] { 2L, 0x1_0000_0001L, long.MinValue })
        {
            a.Clear();
            b.Clear();
            root.TouchBegan(At(1, 10));
            root.TouchBegan(At(second, 90));
            Check(root.InputRouter.CapturedPointerCount == 2, "Two contacts shared a capture.");
            root.TouchMoved(At(1, 90));
            root.TouchMoved(At(second, 10));
            root.TouchEnded(At(1, 90));
            root.TouchesCanceled();
            Check(a.Count == 3 && b.Count == 3 && a[2].Phase == UiPointerPhase.Up && b[2].Phase == UiPointerPhase.Cancel &&
                a[0].PointerId != b[0].PointerId && a.All(e => e.IsPrimary && e.TouchId == 1 && e.PointerId == 1) &&
                b.All(e => !e.IsPrimary && e.TouchId == second && e.PointerId == b[0].PointerId),
                "A crossing contact changed node, identity or primary status.");
        }

        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        using var lower = AddButton(ui);
        lower.RootNode.PointerEventReceived += (_, e) => a.Add(e);
        ui.HandleTouchBegan(At(long.MaxValue, 5));
        using var upper = AddButton(ui);
        upper.RootNode.PointerEventReceived += (_, e) => b.Add(e);
        ui.HandleTouchBegan(At(int.MaxValue, 5));
        Check(a[^1].IsPrimary && !b[^1].IsPrimary && a[^1].PointerId != b[^1].PointerId, "Primary and aliasing must span roots.");
        lower.Dispose();
        Check(a[^1] is { Phase: UiPointerPhase.Cancel, IsPrimary: true, TouchId: long.MaxValue }, "Root removal lost the primary contact.");
        ui.HandleTouchMoved(At(int.MaxValue, 4));
        ui.CancelInput();
        Check(b[^1] is { Phase: UiPointerPhase.Cancel, IsPrimary: false }, "The surviving finger was promoted during cancellation.");
        ui.HandleTouchBegan(At(int.MaxValue, 5));
        Check(b[^1].IsPrimary && b[^1].PointerId == int.MaxValue, "An alias survived the input reset.");
        ui.HandleTouchCanceled(At(int.MaxValue, 5));

        int clicks = 0;
        upper.RootNode.Activated = _ => clicks++;
        ui.HandleMouseDown(5, 5, 1);
        ui.HandleTouchBegan(At(0, 5));
        ui.HandleTouchEnded(At(0, 5));
        Check(clicks == 0, "A touch released the mouse press.");
        ui.HandleMouseUp(5, 5, 1);
        Check(clicks == 1, "The original press was lost.");
    }

    internal static void InputQueries()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        using var handle = AddButton(ui);
        handle.Root.BindHost(() => new FPoint(40, 20), null, null, null);
        ui.ClearFocusedRoot();
        var context = ui.GetInputContext();
        Check(context.SelectedRoot == null && context.InputRoot == handle.Root && context.ActiveScope == handle.RootNode &&
            ui.FocusedRoot == null && ui.GetAccessibilityFocus().Focus == null, "A read selected the fallback root.");
        ui.RestoreFocus();
        Check(ui.FocusedRoot == handle.Root && ui.GetInputContext().FocusedNode == handle.RootNode &&
            ui.HasGamepadContext && ui.IsGamepadScopeActive(handle.RootNode), "Restore did not focus the active scope.");

        var touch = new Touch { IdEnt = long.MaxValue, Location = new FPoint(46, 25) };
        Check(!ui.HandleTouchBegan(touch, false) && !ui.TryGetTouch(touch.IdEnt, out _), "An outside hit was captured.");
        Check(ui.HandleTouchBegan(touch, true) && ui.TryGetTouch(touch.IdEnt, out var state) &&
            state.Root == handle.Root && state.CapturedNode == handle.RootNode && state.LogicalPosition == new UiPoint(46, 25)
            && state.RootPosition == new UiPoint(6, 5) && state.IsPrimary, "Wrong root, owner or coordinate system.");
        touch.Location = new FPoint(90, 95);
        ui.HandleTouchMoved(touch);
        Check(ui.TryGetTouch(touch.IdEnt, out state) && state.RootPosition == new UiPoint(50, 75),
            "Captured move outside the root was lost.");
        handle.Dispose();
        Check(!ui.TryGetTouch(touch.IdEnt, out _), "Detached root retained touch ownership.");

        using var blocker = ui.AddRoot(new UiPanelNode());
        blocker.Root.BlocksPointerInput = true;
        Check(ui.HandleTouchBegan(touch, true) && ui.TryGetTouch(touch.IdEnt, out state) &&
            state.IsBlocked && state.CapturedNode == null && state.RootPosition == null && ui.HasTouchCapture(touch.IdEnt),
            "An opaque miss claimed a node or passed the contact through.");
        ui.HandleTouchEnded(touch);
        Check(!ui.TryGetTouch(touch.IdEnt, out _), "Released blocker contact remained visible.");
    }

    internal static void GamepadBindings()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        var page = new UiPanelNode();
        var first = page.Add(new UiButtonNode());
        var action = page.Add(new UiButtonNode());
        var scroll = page.Add(new UiScrollViewNode { Layout = UiLayoutSpec.Size(80, 40) });
        scroll.Add(new UiPanelNode { Layout = UiLayoutSpec.Size(80, 400) });
        var layer = page.Add(new UiModalLayerNode());
        var group = new UiNavigationGroup();
        first.Navigation.Group = new UiNavigationGroup(group);
        using var handle = ui.AddRoot(page);
        handle.Root.UpdateViewport(160, 120);
        handle.FocusDefault();
        Check(group.Contains(first) && !group.Contains(action) && group.LastFocusedNode == first, "Parent group did not remember focus.");
        group.LastFocusedNode = null;
        Check(group.LastFocusedNode == null && first.Navigation.Group.LastFocusedNode == first, "Clearing parent memory cleared its child.");

        int actions = 0, shortcuts = 0, analog = 0;
        action.Activated = _ => actions++;
        page.GamepadRightStickActionTarget = action;
        page.GamepadCommandRequested = (_, cmd) =>
        {
            if (cmd != GamepadCommand.AlternateAction) return false;
            shortcuts++;
            return true;
        };
        page.GamepadAnalogRequested = (state, _) =>
        {
            if (state.LeftStick.X == 0) return false;
            analog++;
            return true;
        };
        action.GamepadShortcutProvider = () => shortcuts == 0 ? new GamepadHint(GamepadGlyph.Alternate) : null;
        Check(action.GetGamepadShortcut()?.Glyph == GamepadGlyph.Alternate, "Dynamic shortcut unavailable.");
        var neutral = new InputGamePadState(1, InputGamePadButtons.None, default);
        var down = neutral with { RightStick = new InputPoint(0, -1) };
        var shortcut = neutral with { Buttons = InputGamePadButtons.Y };
        ui.HandleGamepadState(neutral, 0);
        ui.HandleGamepadState(down, 1);
        ui.HandleGamepadState(down, 2);
        Check(actions == 1 && handle.InputRouter.FocusedNode == first, "Right stick needs no scroll target and must not repeat the action.");
        action.Enabled = false;
        page.GamepadScrollTarget = scroll;
        ui.HandleGamepadState(neutral, 3);
        ui.HandleGamepadState(down, 4);
        Check(scroll.ScrollY > 0 && handle.InputRouter.FocusedNode == first, "Scrolling stole focus or ignored its target.");
        ui.HandleGamepadState(neutral with { LeftStick = new InputPoint(1, 0) }, 5);
        ui.HandleGamepadState(shortcut, 6);
        Check(analog == 1 && shortcuts == 1 && action.GetGamepadShortcut() == null && ui.GamepadHintsVisible &&
            ui.LastInputMethod == UiInputMethod.Gamepad, "Scope did not receive the shortcut or analog state.");
        layer.PushModal(handle.InputRouter, new UiButtonNode());
        ui.HandleGamepadState(neutral, 7);
        ui.HandleGamepadState(shortcut, 8);
        Check(shortcuts == 1 && ui.HasModalInputScope, "The parent shortcut fired through a modal.");
        layer.PopTopModal(handle.InputRouter);
        ui.HandleGamepadState(default, 9);
        ui.HandleGamepadState(shortcut, 10);
        Check(shortcuts == 1 && !ui.GamepadHintsVisible, "Reconnect repeated a held command.");
        ui.KeyboardGamepadHintsEnabled = true;
        ui.HandleGamepadState(neutral with { IsKeyboard = true }, 11);
        ui.HandleGamepadState(shortcut with { IsKeyboard = true }, 12);
        Check(shortcuts == 2 && ui.GamepadHintsUseKeyboard && ui.LastInputMethod == UiInputMethod.KeyboardGamepad,
            "Keyboard hints did not follow the active input method.");
        ui.NotifyPointerInput();
        Check(!ui.GamepadHintsVisible && !ui.GamepadHintsUseKeyboard && ui.LastInputMethod == UiInputMethod.Pointer,
            "Pointer input retained keyboard hints.");
    }

    internal static void ScopedActions()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        var page = new UiPanelNode();
        var region = page.Add(new UiPanelNode { Layout = UiLayoutSpec.Fill() });
        var toggle = region.Add(new UiToggleNode { Layout = UiLayoutSpec.Size(40, 32) });
        var next = region.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(50, 0, 40, 32) });
        var other = page.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(100, 0, 40, 32) });
        var layer = page.Add(new UiModalLayerNode());
        using var handle = ui.AddRoot(page);
        handle.Root.UpdateViewport(160, 60);
        handle.FocusDefault();
        var router = handle.InputRouter;
        List<string> events = [];
        toggle.Pressed = _ => events.Add("press");
        toggle.Activated = _ => events.Add(toggle.IsChecked ? "on" : "off");
        ui.HandleMouseDown(4, 5, 1);
        ui.HandleMouseUp(4, 5, 1);
        ui.HandleKeyDown(KeyCode.Return);
        ui.HandleKeyUp(KeyCode.Return);
        var neutral = new InputGamePadState(1, InputGamePadButtons.None, default);
        ui.HandleGamepadState(neutral, 0);
        ui.HandleGamepadState(neutral with { Buttons = InputGamePadButtons.A }, 1);
        Check(events.SequenceEqual(["press", "on", "press", "off", "press", "on"]),
            "Mouse, Enter and A must run the override and callback once in order.");
        router.SetFocus(other);
        events.Clear();
        Check(router.Activate(toggle) && router.PressAndActivate(toggle) && router.FocusedNode == other &&
            events.SequenceEqual(["off", "press", "on"]), "Programmatic activation lost control behavior or moved focus.");

        int pages = 0;
        page.CommandRequested = (_, command) => { if (command == UiCommand.PageDown) pages++; return true; };
        Check(!router.RouteCommand(toggle, UiCommand.PageDown, region) && pages == 0 &&
            router.RouteCommand(page, UiCommand.PageDown) && pages == 1, "Explicit bubbling exceeded its boundary.");
        Check(!router.HandleCommand(UiCommand.Activate, region) && router.FocusedNode == other, "Scoped activation reached a sibling.");
        Check(router.HandleCommand(UiCommand.MoveNext, region) && router.FocusedNode == toggle, "Scoped navigation did not enter the region.");
        router.SetFocus(next);
        Check(router.HandleCommand(UiCommand.MoveNext, region) && router.FocusedNode == toggle, "Scoped navigation escaped the region.");
        region.Visible = false;
        Check(!router.Activate(toggle) && !router.RouteCommand(toggle, UiCommand.PageDown), "Hidden subtree accepted a shortcut.");
        region.Visible = true;
        toggle.Enabled = false;
        Check(!router.PressAndActivate(toggle), "Disabled shortcut fired.");
        toggle.Enabled = true;
        int before = events.Count;
        toggle.Pressed = _ => layer.PushModal(router, new UiButtonNode());
        Check(router.PressAndActivate(toggle) && events.Count == before && !router.Activate(other) &&
            !router.HandleCommand(UiCommand.PageDown, page), "Opening a modal in Pressed activated a background target.");
        layer.PopTopModal(router);
        toggle.Pressed = _ => region.RemoveChild(toggle);
        Check(router.PressAndActivate(toggle) && events.Count == before && !router.Activate(toggle), "A detached target was activated.");
        using var overlay = AddButton(ui);
        overlay.FocusDefault();
        Check(!router.Activate(other) && !router.RouteCommand(page, UiCommand.PageDown) && pages == 1, "An inactive root accepted a shortcut.");
    }

    internal static void Detach()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        var lower = AddButton(ui);
        var upper = AddButton(ui);
        var touch = new Touch { IdEnt = 73, Location = new FPoint(5, 5) };
        var cancelled = new List<UiPointerKind>();
        upper.RootNode.PointerEventReceived += (_, e) =>
        {
            if (e.Phase == UiPointerPhase.Cancel) cancelled.Add(e.Kind);
        };
        lower.FocusDefault();
        Check(ui.HandleMouseMove(4, 4) && ui.HandleMouseDown(4, 4, 1) && ui.HandleTouchBegan(touch), "Root did not capture pointers.");
        Check(upper.InputRouter.CapturedPointerCount == 2 && ui.HasTouchCapture(73), "Expected independent touch and mouse captures.");
        upper.Dispose();
        Check(upper.InputRouter.CapturedPointerCount == 0 && upper.InputRouter.ActiveTouchPositions.Count == 0 &&
            !ui.HasTouchCapture(73) && !upper.RootNode.IsHovered && upper.InputRouter.HoveredNode == null,
            "Detaching a root left stale capture or hover state.");
        Check(cancelled.Count == 2 && cancelled.Contains(UiPointerKind.Mouse) && cancelled.Contains(UiPointerKind.Touch),
            "Detaching a root must cancel each pointer exactly once.");
        Check(ui.FocusedRoot == lower.Root && !ui.HandleTouchEnded(touch), "Focus or touch leaked to the wrong root.");
        Check(ui.HandleMouseDown(5, 5, 1) && ui.HandleMouseUp(5, 5, 1), "The next root could not capture the mouse.");
        lower.Dispose();
    }

    internal static void ReentrantDispatch()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        using var lower = AddButton(ui);
        var upper = AddButton(ui);
        upper.RootNode.PointerEventReceived += (_, e) =>
        {
            if (e.Phase == UiPointerPhase.Down) upper.Dispose();
        };
        Check(ui.HandleMouseDown(3, 3, 1) && upper.IsDisposed, "Expected the mouse handler to close its root.");
        Check(ui.HandleMouseDown(3, 3, 1) && lower.InputRouter.CapturedPointerCount == 1,
            "Mouse down restored capture on an already detached root.");
        int releases = 0, cancels = 0;
        lower.RootNode.PointerEventReceived += (_, e) =>
        {
            if (e.Phase == UiPointerPhase.Cancel) cancels++;
            if (e.Phase == UiPointerPhase.Up) { releases++; ui.CancelInput(); }
        };
        ui.HandleMouseUp(3, 3, 1);
        Check(releases == 1 && cancels == 0 && lower.InputRouter.CapturedPointerCount == 0,
            "Reentrant cancellation delivered two terminal events to the same pointer.");

        var overlay = AddButton(ui);
        overlay.RootNode.PointerEventReceived += (_, e) =>
        {
            if (e.Phase == UiPointerPhase.Down) overlay.Dispose();
        };
        var touch = new Touch { IdEnt = 19, Location = new FPoint(4, 4) };
        Check(ui.HandleTouchBegan(touch) && overlay.IsDisposed && !ui.HasTouchCapture(19) && !ui.HandleTouchEnded(touch),
            "Touch down restored capture on an already detached root.");
    }

    internal static void RegistrationLifetime()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        var page = new UiButtonNode();
        using var old = ui.AddScreenNode(page, null, null, null, null, null, null, null);
        using var replacement = ui.AddScreenNode(page, null, null, null, null, null, null, null);
        old.Dispose();
        replacement.FocusDefault();
        Check(old.IsDisposed && old.InputRouter == null && replacement.InputRouter.FocusedNode == page,
            "A stale page handle must not remove its replacement.");

        int polls = 0, updates = 0;
        UiScreenNodeHandle changing = null;
        changing = ui.AddScreenNode(new UiPanelNode(), () => updates++, null, null, null, null, null, () =>
        {
            if (++polls == 2) changing?.Dispose();
            return true;
        });
        Check(polls == 1, "Pointer blocking polled the mouse delegate twice.");
        ui.Update();
        Check(changing.IsDisposed && polls == 2 && updates == 0 && ui.ScreenRoot.BlocksPointerInput,
            "A page removed from a predicate was updated or changed the surviving page's hit policy.");

        UiScreenNodeHandle duringResize = null;
        duringResize = ui.AddScreenNode(new UiPanelNode(), () => updates++, _ => duringResize?.Dispose(), null, null, null, null, null);
        app.Resize(128, 96, 128, 96);
        ui.Update();
        Check(duringResize.IsDisposed && updates == 0, "Resize callbacks may close their own page.");
        using var transient = new ClosingScreen();
        transient.AddedToManager(ui);
        Check(!transient.IsAdded && transient.RootNode.Parent == null, "Initial Resize resurrected a closed controller.");

        var root = new UiRoot(new UiButtonNode());
        using var original = ui.AddRoot(root);
        ui.UnregisterRoot(root);
        using var current = ui.AddRoot(root);
        original.Dispose();
        current.FocusDefault();
        Check(original.IsDisposed && ui.FocusedRoot == root && root.RootNode.IsFocused, "The old root handle detached a reused tree.");
        int forwarded = 0;
        root.RootNode.KeyDownReceived += (_, _) => forwarded++;
        root.KeyDownReceived += _ => current.Dispose();
        ui.HandleKeyDown(KeyCode.Space);
        Check(forwarded == 0 && root.Services == null && !root.RootNode.IsFocused,
            "An input delegate forwarded a key into a detached tree.");
        ui.Dispose();
        Check(replacement.IsDisposed && page.Parent == null && ui.ScreenRoot.Services == null, "UI disposal kept a page or service alive.");
    }

    private sealed class ClosingScreen() : UiScreenController(new UiButtonNode())
    {
        public override void Resize(int x, int y, int width, int height) => RemovedFromManager();
    }

    internal static void ModalNavigation()
    {
        var container = new UiPanelNode();
        var outside = container.Add(new UiButtonNode());
        var layer = container.Add(new UiModalLayerNode());
        var root = new UiRoot(container);
        var router = root.InputRouter;
        router.SetFocus(outside);
        var dialog = new UiPanelNode();
        var only = dialog.Add(new UiButtonNode());
        layer.PushModal(router, dialog);
        Check(router.FocusedNode == only, "The modal did not receive focus.");
        root.KeyDown(KeyCode.Tab);
        root.KeyUp(KeyCode.Tab);
        Check(router.FocusedNode == only, "Tab escaped a modal without a separate focus scope.");
        layer.PopTopModal(router);
        Check(router.FocusedNode == outside, "Closing the modal did not restore focus.");

        layer.PushModal(router, new UiPanelNode());
        Check(router.FocusedNode == null && root.BackButtonPress() && !layer.HasModal && router.FocusedNode == outside,
            "A modal without focusable children must still receive Back and restore focus.");
    }

    internal static void TabOrder()
    {
        var panel = new UiPanelNode();
        var first = panel.Add(new UiButtonNode());
        var skipped = panel.Add(new UiButtonNode());
        var last = panel.Add(new UiButtonNode());
        var earlier = panel.Add(new UiButtonNode());
        skipped.Navigation.IsTabStop = false;
        first.Navigation.TabIndex = skipped.Navigation.TabIndex = last.Navigation.TabIndex = int.MaxValue;
        earlier.Navigation.TabIndex = -1;
        var router = new UiInputRouter(panel);

        void Move(UiCommand command, UiNode expected)
        {
            Check(router.HandleCommand(command) && router.FocusedNode == expected, "Wrong tab order or wrap target.");
        }

        Move(UiCommand.MovePrevious, last);
        Move(UiCommand.MoveNext, earlier);
        Move(UiCommand.MoveNext, first);
        Move(UiCommand.MoveNext, last);
        Move(UiCommand.MovePrevious, first);
        router.SetFocus(skipped);
        Move(UiCommand.MoveNext, last);
        router.SetFocus(skipped);
        Move(UiCommand.MovePrevious, first);
        earlier.Enabled = false;
        Check(router.FocusDefault() && router.FocusedNode == first, "The maximum tab index is still a valid default.");
    }

    internal static void ScreenNavigation()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        using var background = ui.AddScreenNode(new UiButtonNode(), null, null, null, null, null, null, null);
        var page = new UiPanelNode();
        var first = page.Add(new UiButtonNode());
        var second = page.Add(new UiButtonNode());
        var layer = page.Add(new UiModalLayerNode());
        using var front = ui.AddScreenNode(page, null, null, null, null, null, null, null);
        front.FocusDefault();
        ui.HandleKeyDown(KeyCode.Tab);
        ui.HandleKeyUp(KeyCode.Tab);
        Check(front.InputRouter.FocusedNode == second, "Tab skipped the next control on this page.");
        ui.HandleKeyDown(KeyCode.Tab);
        ui.HandleKeyUp(KeyCode.Tab);
        Check(front.InputRouter.FocusedNode == first, "Tab reached a background page.");

        var neutral = new InputGamePadState(0, InputGamePadButtons.None, default);
        var next = neutral with { Buttons = InputGamePadButtons.RightShoulder };
        ui.HandleGamepadState(neutral, 0);
        ui.HandleGamepadState(next, 0.1);
        Check(front.InputRouter.FocusedNode == second && ui.IsGamepadScopeActive(page), "Gamepad traversal missed the active page.");
        var dialog = new UiPanelNode();
        var confirm = dialog.Add(new UiButtonNode());
        var cancel = dialog.Add(new UiButtonNode());
        layer.PushModal(front.InputRouter, dialog);
        ui.HandleGamepadState(next, 1);
        Check(front.InputRouter.FocusedNode == confirm && ui.IsGamepadScopeActive(dialog) && ui.GetAccessibilityFocus() == (dialog, confirm),
            "Held gamepad input crossed a modal boundary or the active scopes disagree.");
        ui.HandleGamepadState(neutral, 1.1);
        ui.HandleGamepadState(next, 1.2);
        Check(front.InputRouter.FocusedNode == cancel, "A fresh gamepad command did not move inside the dialog.");
        layer.PopTopModal(front.InputRouter);
        Check(front.InputRouter.FocusedNode == second, "Closing the dialog lost the previous page focus.");
    }

    internal static void FocusRedirect()
    {
        var panel = new UiPanelNode();
        var first = panel.Add(new UiButtonNode());
        var second = panel.Add(new UiButtonNode());
        var redirected = panel.Add(new UiButtonNode());
        var router = new UiInputRouter(panel);
        router.SetFocus(first);
        first.FocusChanged += (_, focused) =>
        {
            if (!focused) router.SetFocus(redirected);
        };
        router.SetFocus(second);
        Check(router.FocusedNode == redirected && redirected.IsFocused && !second.IsFocused && !first.IsFocused,
            "An outer focus change overwrote the callback's selection or left two controls focused.");
    }

    internal static void CancelRepeat()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var ui = app.UI;
        var field = new UiTextInputNode { Text = "abcd" };
        using var editor = ui.AddRoot(field);
        editor.Root.AutoUpdateViewportFromScreen = false;
        editor.FocusDefault();
        field.SetCursorIndex(4);
        ui.HandleKeyDown(KeyCode.Back);
        Check(field.Text == "abc", "The initial keypress must edit the focused input.");
        ui.CancelInput();
        for (int i = 0; i < 32; i++) editor.Root.Update();
        Check(field.Text == "abc", "Text deletion repeated after input cancellation.");

        ui.HandleKeyDown(KeyCode.Back);
        using var overlay = AddButton(ui);
        overlay.FocusDefault();
        for (int i = 0; i < 32; i++) editor.Root.Update();
        Check(field.Text == "ab", "The inactive root kept repeating the held key.");
    }

    private static UiRootHandle AddButton(UiManager ui)
    {
        var handle = ui.AddRoot(new UiButtonNode { Layout = UiLayoutSpec.Fill() });
        handle.Root.AutoUpdateViewportFromScreen = false;
        handle.Root.UpdateViewport(32, 32);
        return handle;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
