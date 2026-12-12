using WindEngine.Input;
using WindEngine;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Input;

internal static class UiFocusTests
{
    internal static void InvalidFocus()
    {
        var panel = new UiPanelNode();
        var branch = panel.Add(new UiPanelNode());
        int activations = 0;
        int routedKeys = 0;
        var button = branch.Add(new UiButtonNode { Activated = _ => activations++ });
        button.KeyDownReceived += (_, _) => routedKeys++;
        button.KeyUpReceived += (_, _) => routedKeys++;
        button.TextInputReceived += (_, _) => routedKeys++;
        var root = new UiRoot(panel);
        var router = root.InputRouter;
        router.SetFocus(button);
        Check(root.KeyDown(KeyCode.Space) && activations == 1, "Space activates a live focused button.");

        panel.ClearChildren();
        Check(!root.KeyDown(KeyCode.Space) && activations == 1 && routedKeys == 1 && router.FocusedNode is null && !button.IsFocused,
            "Space ignores and clears focus in a removed subtree.");

        panel.AddChild(branch);
        router.SetFocus(button);
        branch.Visible = false;
        Check(!router.HandleCommand(UiCommand.Activate) && activations == 1 && router.FocusedNode is null,
            "Direct activation ignores focus under a hidden parent.");

        branch.Visible = true;
        router.SetFocus(button);
        branch.Enabled = false;
        root.KeyUp(KeyCode.Space);
        Check(routedKeys == 1 && router.FocusedNode is null, "Key release ignores focus under a disabled parent.");

        branch.Enabled = true;
        router.SetFocus(button);
        branch.RemoveChild(button);
        root.KeyChar(new('x'));
        Check(routedKeys == 1 && router.FocusedNode is null, "Text input ignores a removed target.");

        branch.AddChild(button);
        router.SetFocus(button);
        const int warmup = 512, measured = 4096;
        long focused = MeasureSpace(root, warmup, measured);
        Check(activations == 1 + warmup + measured, "Every measured Space activates the live button.");
        panel.ClearChildren();
        long unfocused = MeasureSpace(root, warmup, measured);
        Check(activations == 1 + warmup + measured && unfocused == 0, "Space without a valid focus has no activation or allocation.");
        Console.WriteLine($"Space key down/up through UiRoot: {warmup} warmup, {measured} measured, thread {Environment.CurrentManagedThreadId}, {focused} B with a button callback, {unfocused} B without a focus target.");
    }

    private static long MeasureSpace(UiRoot root, int warmup, int measured)
    {
        for (int i = 0; i < warmup; i++)
        {
            root.KeyDown(KeyCode.Space);
            root.KeyUp(KeyCode.Space);
        }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < measured; i++)
        {
            root.KeyDown(KeyCode.Space);
            root.KeyUp(KeyCode.Space);
        }
        return GC.GetAllocatedBytesForCurrentThread() - start;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
