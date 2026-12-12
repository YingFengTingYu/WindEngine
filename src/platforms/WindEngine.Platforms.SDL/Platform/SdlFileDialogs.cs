using WindEngine.App;
using WindEngine.App.Services;
using System.Diagnostics;
using WindEngine.UI.Overlays;

namespace WindEngine.Platforms.SDL.Platform;

internal sealed class SdlFileDialogs(Func<Application> app, Func<nint> owner, string directory)
{
    internal async Task<PickedFile> PickAsync()
    {
        if (OperatingSystem.IsWindows()) return await Win32FileDialogs.PickAsync(owner());
        var tool = FindDialogTool();
        if (tool == null) return await FolderFileDialogs.PickAsync(app(), Path.Combine(directory, "imports"));

        string path = await ShowAsync(tool, null);
        return path == null ? null : new PickedFile(Path.GetFileName(path), File.OpenRead(path));
    }

    internal async Task<bool> SaveAsync(string name, Stream source)
    {
        if (OperatingSystem.IsWindows()) return await Win32FileDialogs.SaveAsync(owner(), name, source);
        var tool = FindDialogTool();
        if (tool == null) return await FolderFileDialogs.SaveAsync(Path.Combine(directory, "exports"), name, source);

        string path = await ShowAsync(tool, name);
        if (path == null) return false;
        await FileDialogStorage.SaveAsync(path, source);
        return true;
    }

    private static string FindDialogTool()
    {
        foreach (string tool in new[] { "zenity", "kdialog" })
        {
            foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Path.IsPathFullyQualified(directory)) continue;
                string path = Path.Combine(directory, tool);
                if (File.Exists(path)) return path;
            }
        }
        return null;
    }

    private static async Task<string> ShowAsync(string tool, string name)
    {
        ProcessStartInfo start = new(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileName(tool) == "zenity")
        {
            start.ArgumentList.Add("--file-selection");
            if (name != null)
            {
                start.ArgumentList.Add("--save");
                start.ArgumentList.Add("--confirm-overwrite");
                start.ArgumentList.Add("--filename=" + name);
            }
        }
        else
        {
            start.ArgumentList.Add(name == null ? "--getopenfilename" : "--getsavefilename");
            start.ArgumentList.Add(name ?? "");
        }

        using Process dialog = Process.Start(start) ?? throw new IOException("Could not launch the file dialog.");
        Task<string> output = dialog.StandardOutput.ReadToEndAsync();
        Task<string> error = dialog.StandardError.ReadToEndAsync();
        await dialog.WaitForExitAsync().ConfigureAwait(false);
        string path = (await output.ConfigureAwait(false)).TrimEnd('\r', '\n');
        string details = await error.ConfigureAwait(false);
        if (dialog.ExitCode == 1) return null;
        if (dialog.ExitCode != 0) throw new IOException($"File dialog failed ({dialog.ExitCode}): {details}");
        return path.Length == 0 ? null : path;
    }
}
