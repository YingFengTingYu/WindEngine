namespace WindEngine.App.Services;

/// <summary>Copies a completed export into a user-selected filesystem location.</summary>
public static class FileDialogStorage
{
    public static async Task SaveAsync(string path, Stream source, bool overwrite = true)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".wind-{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await source.CopyToAsync(output).ConfigureAwait(false);
            BclCompat.MoveFile(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
