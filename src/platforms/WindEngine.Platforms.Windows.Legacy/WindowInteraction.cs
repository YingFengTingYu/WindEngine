using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using WindEngine.App.Services;

namespace WindEngine.Platforms.Windows.Legacy
{
    internal static class WindowInteraction
    {
        internal static SystemInteraction Create(WindowsLegacyHost owner) => new(
            () => Pick(owner.InvokeOnRenderThread(() => SelectFile(owner, null))),
            (name, source) => Save(owner.InvokeOnRenderThread(() => SelectFile(owner, name)), source),
            OpenUrl,
            (title, error) =>
            {
                owner.InvokeOnRenderThread(() =>
                {
                    MessageBox.Show(owner, error.ToString(), title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
                return Task.CompletedTask;
            });

        private static string SelectFile(IWin32Window owner, string name)
        {
            using FileDialog dialog = name == null
                ? new OpenFileDialog { CheckFileExists = true }
                : new SaveFileDialog
                {
                    FileName = name,
                    DefaultExt = Path.GetExtension(name).TrimStart('.'),
                    OverwritePrompt = true
                };
            dialog.RestoreDirectory = true;
            dialog.Filter = "All files|*.*";
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
        }

        internal static Task<PickedFile?> Pick(string path) =>
            Task.FromResult(path == null ? null : new PickedFile(Path.GetFileName(path), File.OpenRead(path)));

        internal static async Task<bool> Save(string path, Stream source)
        {
            if (path == null) return false;
            await FileDialogStorage.SaveAsync(path, source).ConfigureAwait(false);
            return true;
        }

        private static Task<bool> OpenUrl(Uri url)
        {
            // SystemInteraction accepts only absolute HTTP(S) URLs.
            try
            {
                using var opened = Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                return Task.FromResult(true);
            }
            catch (Win32Exception) { return Task.FromResult(false); }
        }
    }
}
