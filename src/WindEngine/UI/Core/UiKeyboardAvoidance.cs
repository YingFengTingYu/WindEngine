using WindEngine.UI.Controls;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Core;

/// <summary>Applies temporary keyboard displacement without changing the authored layout.</summary>
internal sealed class UiKeyboardAvoidance
{
    private const float Margin = 16;
    private readonly List<(UiScrollViewNode View, float AppliedY)> scrolls = [];
    private (UiTextInputNode Editor, int Caret, float Top, float Bottom) lastEdit;
    private UiNode surface;

    internal void Reset(UiNode root)
    {
        root.RootKeyboardOffsetY = 0;
        lastEdit = default;
        SetSurface(root, null);
        RestoreScrolls(root, 0);
    }

    private void SetSurface(UiNode root, UiNode next)
    {
        if (surface == next) return;
        if (surface?.Tree.Root == root) surface.KeyboardOffsetY = 0;
        surface = next;
    }

    private void RestoreScrolls(UiNode root, int keep)
    {
        while (scrolls.Count > keep)
        {
            var previous = scrolls[^1].View;
            scrolls.RemoveAt(scrolls.Count - 1);
            if (previous.Tree.Root == root) previous.RestoreKeyboardScroll();
        }
    }

    internal void Update(UiNode root, UiTextInputNode editor)
    {
        var input = editor?.ActiveTextInput;
        int height = input is { Enabled: true } ? input.VirtualKeyboardHeight : 0;
        if (height <= 0 || root.Services?.Viewport is not { } screen ||
            screen.PixelHeight - height >= screen.ContentPixels.Y + screen.ContentPixels.Height)
        {
            Reset(root);
            return;
        }

        float origin = root.RootOrigin.Y;
        float top = root.Services.SafeAreaBounds.Top - origin;
        float bottom = screen.Transform.PixelsToLogical(0, Math.Max(0, screen.PixelHeight - height)).Y - origin;
        int count = 0;
        float available = bottom - top;
        float outerScroll = 0;
        bool manuallyScrolled = false;
        UiNode dialog = null, dock = null;
        for (UiNode node = editor; node != null; node = node.Parent)
        {
            if (node.DockAboveKeyboard) dock ??= node;
            if (node is UiScrollViewNode view)
            {
                if (count < scrolls.Count && scrolls[count].View != view) RestoreScrolls(root, count);
                if (editor.Tree.Root != root || editor.ActiveTextInput != input) return;
                if (count == scrolls.Count) scrolls.Add((view, view.ScrollY));
                manuallyScrolled |= view.ScrollY != scrolls[count].AppliedY;
                count++;
                available = Math.Min(available, view.GetAbsoluteBounds().Height);
                outerScroll += view.KeyboardScrollY;
            }
            if (node is UiDialogNode || node.Parent is UiModalLayerNode layer && layer.TopModal == node)
            {
                dialog = node;
                break;
            }
        }

        RestoreScrolls(root, count);
        SetSurface(root, dialog ?? dock);
        // ScrollChanged can close a page or redirect focus.
        if (editor.Tree.Root != root || editor.ActiveTextInput != input) return;

        // Let a user scroll away from the field. Resume following it on the next edit or resize.
        var edit = (editor, editor.CursorIndex, top, bottom);
        if (manuallyScrolled && edit == lastEdit && !editor.IsComposing) return;
        lastEdit = edit;
        float scale = surface?.Parent?.GetAbsoluteTransform().ScaleY ?? 1;
        float previousOffset = (surface?.KeyboardOffsetY ?? 0) * scale;
        for (int i = 0; i < scrolls.Count; i++)
        {
            // Consume the natural range from inside out. Only the outer viewport needs extra
            // space. Exclude last frame's outer motion to avoid oscillation on repeated updates.
            var view = scrolls[i].View;
            outerScroll -= view.KeyboardScrollY;
            float shift = surface?.ContainsNode(view) == true ? previousOffset : 0;
            var target = editor.GetKeyboardAvoidanceBounds(available).Offset(0, shift - previousOffset);
            view.RevealAboveKeyboard(target, top + shift - outerScroll, bottom + shift - outerScroll,
                Margin, i == scrolls.Count - 1);
            if (editor.Tree.Root != root || editor.ActiveTextInput != input) return;
            scrolls[i] = (view, view.ScrollY);
        }

        // Absolute geometry includes last frame's local translation but excludes the root pan.
        var bounds = editor.GetKeyboardAvoidanceBounds(available).Offset(0, -previousOffset);
        float margin = Math.Clamp((bottom - top - bounds.Height) / 2, 0, Margin);
        float offset = Math.Min(0, Math.Max(bottom - bounds.Bottom - margin, top + margin - bounds.Top));
        if (count > 0 && bounds.Bottom <= bottom + .001f) offset = 0;
        if (surface != null && scale > 0)
        {
            var bar = surface.GetAbsoluteBounds();
            if (dialog == null && bar.Height <= bottom - top)
                offset = Math.Min(0, bottom - (bar.Bottom - previousOffset));

            // Even an unclipped parent restricts hit testing to its own bounds.
            float local = offset;
            for (var parent = surface.Parent; parent != null; parent = parent.Parent)
                local = Math.Min(0, Math.Max(local, parent.GetAbsoluteBounds().Top - bounds.Top));
            surface.KeyboardOffsetY = local / scale;
            offset -= local;
        }
        root.RootKeyboardOffsetY = (int)MathF.Floor(offset);
    }
}
