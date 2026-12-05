using WindEngine;
using WindEngine.UI;

internal static class NewUiTests
{
    internal static void ComboBox()
    {
        var page = new UiPanelNode { Layout = UiLayoutSpec.Size(160, 120) };
        var box = page.Add(new UiComboBoxNode { Layout = UiLayoutSpec.Absolute(100, 90, 60, 24) });
        var layer = page.Add(new UiPopupLayerNode());
        box.SetItems(["First", "Second", "Third"], 1);
        page.Measure(new(160, 120));
        page.Arrange(new(0, 0, 160, 120));
        var root = new UiRoot(page);
        var router = root.InputRouter;
        router.SetFocus(box);
        int changes = 0;
        box.SelectionChanged += (_, _) => changes++;
        root.KeyDown(KeyCode.Space);
        var menu = (UiListNode)layer.TopModal;
        Check(menu.Bounds.Bottom == 90 && menu.Bounds.Right <= 160 && router.FocusedNode == menu.Items[1], "Place above the anchor and focus the selected option.");
        router.HandleCommand(UiCommand.MoveDown);
        router.HandleCommand(UiCommand.Cancel);
        Check(box.SelectedIndex == 1 && changes == 0 && !box.IsOpen && router.FocusedNode == box, "Cancel preserves value and restores focus.");
        box.Open(router);
        router.HandleCommand(UiCommand.MoveDown);
        router.HandleCommand(UiCommand.Activate);
        Check(box.SelectedIndex == 2 && changes == 1 && !box.IsOpen, "Commit once.");
        box.Open(router);
        router.HandlePointer(new(UiPointerKind.Touch, 3, new(2,2), new(2,2), UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
        Check(!box.IsOpen && changes == 1, "An outside press dismisses the list.");
        box.Open(router);
        page.RemoveChild(box);
        Check(!layer.HasModal, "Removing an open anchor closes the popup.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
