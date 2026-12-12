using WindEngine.Input;
using WindEngine.App.Services;
using WindEngine;
using WindEngine.UI.Overlays;

internal static class SystemInteractionTests
{
    internal static async Task RunAsync()
    {
        var selection = new TaskCompletionSource<PickedFile>();
        var interaction = new SystemInteraction(() => selection.Task, (_, _) => Task.FromResult(false),
            _ => Task.FromResult(false), (_, _) => Task.CompletedTask);
        Task<PickedFile> open = interaction.PickFileAsync();
        using var source = new MemoryStream([1, 2, 3]);
        await ThrowsAsync<InvalidOperationException>(() => interaction.SaveFileAsync("save.bin", source));
        selection.SetResult(null);
        Check(await open == null);
        Check(!await interaction.SaveFileAsync("save.bin", source));
        await ThrowsAsync<ArgumentException>(() => interaction.SaveFileAsync("../save.bin", source));
        await ThrowsAsync<ArgumentException>(() => interaction.OpenUrlAsync(new Uri("file:///save.bin")));
        Check(!await interaction.OpenUrlAsync(new Uri("https://example.com/")));

        string directory = Path.Combine(Path.GetTempPath(), $"wind-transfer-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "save.bin");
        try
        {
            await File.WriteAllBytesAsync(path, [9]);
            using var failing = new InterruptedSource();
            await ThrowsAsync<IOException>(() => FileDialogStorage.SaveAsync(path, failing));
            Check((await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(new byte[] { 9 }));
            Check(Directory.GetFiles(directory).Length == 1);

            await ThrowsAsync<IOException>(() => FolderFileDialogs.SaveAsync(directory, "save.bin", source));
            Check((await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(new byte[] { 9 }));
            Check(Directory.GetFiles(directory).Length == 1);

            source.Position = 1;
            await FileDialogStorage.SaveAsync(path, source);
            Check((await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(new byte[] { 2, 3 }));
            Check(source.CanRead);
            CheckFolderPicker(directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void CheckFolderPicker(string directory)
    {
        using var app = new TestApp(TestGraphics.Create(new TestHost()));
        app.Resize(400, 300, 400, 300);
        app.Initialize();
        Task<PickedFile> pick;
        using (app.Loop.Enter()) pick = FolderFileDialogs.PickAsync(app, directory);
        app.UI.Update();
        Check(app.UI.HandleKeyDown(KeyCode.Return));
        Check(SpinWait.SpinUntil(() =>
        {
            app.Loop.Pump();
            return pick.IsCompleted;
        }, TimeSpan.FromSeconds(2)));
        PickedFile selected = pick.GetAwaiter().GetResult();
        Check(selected?.Name == "save.bin");
        using Stream content = selected.Content;
        Check(content.ReadByte() == 2);
    }

    private static async Task ThrowsAsync<T>(Func<Task> operation) where T : Exception
    {
        try { await operation(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("System interaction contract failed.");
    }

    private sealed class InterruptedSource : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 7 }, cancellationToken);
            throw new IOException("Simulated interruption");
        }
    }
}
