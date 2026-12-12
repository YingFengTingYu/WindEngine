using WindEngine.App;
using WindEngine.App.Services;
using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Overlays;

/// <summary>File selection in an application-owned transfer folder on hosts without a system picker.</summary>
public static class FolderFileDialogs
{
    private const int PageSize = 5;

    public static async Task<PickedFile> PickAsync(Application app, string directory)
    {
        ArgumentNullException.ThrowIfNull(app);
        Directory.CreateDirectory(directory);
        string[] files = Directory.GetFiles(directory);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var selection = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using TrueTypeFont font = app.Fonts.Create(16);
        var dialog = new UiDialogNode
        {
            Layout = UiLayoutSpec.Fill(),
            FillColor = new Color(9, 16, 23, 242),
            BackRequested = _ => selection.TrySetResult(null),
            CancelRequested = _ => selection.TrySetResult(null),
        };
        var pathLabel = new UiLabelNode
        {
            Text = directory,
            Layout = UiLayoutSpec.Top(12, 4, 12, 28),
            Font = font,
        };
        dialog.AddChild(pathLabel);
        var rows = new UiButtonNode[PageSize];
        int page = 0;
        int pageCount = Math.Max(1, (files.Length + PageSize - 1) / PageSize);
        for (int i = 0; i < rows.Length; i++)
        {
            int row = i;
            rows[i] = AddButton("", UiLayoutSpec.Top(12, 34 + i * 31, 12, 28),
                () => selection.TrySetResult(files[page * PageSize + row]));
        }

        UiButtonNode previous = null;
        UiButtonNode next = null;
        previous = AddButton("Previous", UiLayoutSpec.Anchored(0, 1, 100, 30, UiHorizontalAlignment.Left, UiVerticalAlignment.Bottom),
            () => ChangePage(page - 1));
        next = AddButton("Next", UiLayoutSpec.Anchored(0.5f, 1, 100, 30, UiHorizontalAlignment.Center, UiVerticalAlignment.Bottom),
            () => ChangePage(page + 1));
        var cancel = AddButton("Cancel", UiLayoutSpec.Anchored(1, 1, 100, 30, UiHorizontalAlignment.Right, UiVerticalAlignment.Bottom),
            () => selection.TrySetResult(null));
        if (files.Length == 0)
            dialog.AddChild(new UiLabelNode { Text = "No files in this folder", Font = font, Layout = UiLayoutSpec.Top(12, 35, 12, 30) });

        using UiRootHandle handle = app.UI.AddRoot(new UiRoot(dialog)
        {
            DrawWithManager = true,
            UpdateWithManager = true,
            BlocksPointerInput = true,
        });
        handle.BringToFront();
        ChangePage(0);
        handle.SetFocused();
        handle.InputRouter.SetFocus(files.Length == 0 ? cancel : rows[0]);
        using var lifetime = app.Loop.Lifetime.Register(() =>
        {
            handle.Dispose();
            font.Dispose();
            selection.TrySetCanceled();
        });

        string path = await selection.Task.WaitAsync(app.Loop.Lifetime);
        return path == null ? null : new PickedFile(Path.GetFileName(path), File.OpenRead(path));

        UiButtonNode AddButton(string text, UiLayoutSpec layout, Action activate)
        {
            var node = new UiButtonNode { Text = text, Font = font, Layout = layout, Activated = _ => activate() };
            dialog.AddChild(node);
            return node;
        }

        void ChangePage(int index)
        {
            if ((uint)index >= (uint)pageCount) return;
            page = index;
            for (int row = 0; row < rows.Length; row++)
            {
                int file = page * PageSize + row;
                rows[row].Visible = file < files.Length;
                rows[row].Text = rows[row].Visible ? Path.GetFileName(files[file]) : string.Empty;
            }
            previous.Enabled = page != 0;
            next.Enabled = page != pageCount - 1;

        }
    }

    public static async Task<bool> SaveAsync(string directory, string name, Stream source)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name);
        // Transfer folders have no native overwrite prompt.
        await FileDialogStorage.SaveAsync(path, source, overwrite: false).ConfigureAwait(false);
        return true;
    }
}
