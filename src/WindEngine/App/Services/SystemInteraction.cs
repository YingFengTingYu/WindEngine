namespace WindEngine.App.Services;

/// <summary>A selected file. Dispose the stream when finished reading it.</summary>
public sealed record PickedFile(string Name, Stream Content);

/// <summary>User-facing actions supplied by the window or browser host.</summary>
public sealed class SystemInteraction(
    Func<Task<PickedFile>> pickFile,
    Func<string, Stream, Task<bool>> saveFile,
    Func<Uri, Task<bool>> openUrl,
    Func<string, Exception, Task> showException)
{
    private int fileDialogOpen;

    internal static SystemInteraction Unavailable => new(
        () => Task.FromException<PickedFile>(new PlatformNotSupportedException("File selection is unavailable.")),
        (_, _) => Task.FromException<bool>(new PlatformNotSupportedException("File saving is unavailable.")),
        _ => Task.FromResult(false),
        (title, error) =>
        {
            Console.Error.WriteLine($"{title}: {error}");
            return Task.CompletedTask;
        });

    /// <summary>Returns null if the user cancels. Only one file dialog can be open at a time.</summary>
    public Task<PickedFile> PickFileAsync() => RunFileDialog(pickFile);

    /// <summary>Reads from the current stream position without closing it. Returns false if canceled.</summary>
    public Task<bool> SaveFileAsync(string suggestedName, Stream source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suggestedName);
        ArgumentNullException.ThrowIfNull(source);
        if (suggestedName is "." or ".." || suggestedName.IndexOfAny(['/', '\\', ':', '\0', '\r', '\n']) >= 0)
            throw new ArgumentException("Use a file name without a directory.", nameof(suggestedName));
        return RunFileDialog(() => saveFile(suggestedName, source));
    }

    /// <summary>Requests an external HTTP(S) link. False means the system could not open it.</summary>
    public Task<bool> OpenUrlAsync(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Use an absolute HTTP or HTTPS URL.", nameof(url));
        return openUrl(url);
    }

    /// <summary>Displays an exception without terminating the application.</summary>
    public Task ShowExceptionAsync(string title, Exception exception)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(exception);
        return showException(title, exception);
    }

    private async Task<T> RunFileDialog<T>(Func<Task<T>> operation)
    {
        if (Interlocked.Exchange(ref fileDialogOpen, 1) != 0)
            throw new InvalidOperationException("A file dialog is already open.");
        try
        {
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref fileDialogOpen, 0);
        }
    }
}
