using System.Text;
using static Vita.SceCommonDialogStatus;

namespace WindEngine.Platforms.Vita.Homebrew;

// Requests can originate on workers. Only open a common dialog between frames on the host thread.
internal sealed unsafe class VitaMessages(string directory) : IDisposable
{
    private readonly Queue<(string Message, TaskCompletionSource Completion)> queue = new();
    private bool closed;
    internal bool Pending => Volatile.Read(ref pending);
    private bool pending;

    internal Task Report(string title, Exception error)
    {
        string report = $"{title}: {error}";
        Console.Error.WriteLine(report);
        lock (queue)
        {
            if (closed) return Task.CompletedTask;
            try { File.WriteAllText(Path.Combine(directory, "last-error.txt"), report); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(e.Message); }
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            queue.Enqueue(($"{title}\n{error.Message}", completion));
            Volatile.Write(ref pending, true);
            return completion.Task;
        }
    }

    internal void Pump(Action present, Func<bool> poll)
    {
        (string message, TaskCompletionSource completion) request;
        lock (queue)
        {
            if (!queue.TryDequeue(out request)) return;
            Volatile.Write(ref pending, queue.Count != 0);
        }
        try
        {
            Show(request.message, present, poll);
            request.completion.TrySetResult();
        }
        catch (Exception e)
        {
            request.completion.TrySetException(e);
            throw;
        }
    }

    private static void Show(string message, Action present, Func<bool> poll)
    {
        Span<byte> buffer = stackalloc byte[512];
        Encoding.UTF8.GetEncoder().Convert(message.Replace('\0', ' '), buffer[..^1], true, out _, out int size, out _);
        buffer[size] = 0;
        fixed (byte* text = buffer)
        {
            SceMsgDialogParam param;
            sceMsgDialogParamInit(&param);
            var user = new SceMsgDialogUserMessageParam
            {
                buttonType = (int)SceMsgDialogButtonType.SCE_MSG_DIALOG_BUTTON_TYPE_OK,
                msg = (sbyte*)text
            };
            param.mode = (int)SceMsgDialogMode.SCE_MSG_DIALOG_MODE_USER_MSG;
            param.userMsgParam = &user;
            int rc = sceMsgDialogInit(&param);
            if (rc < 0)
            {
                Console.Error.WriteLine($"sceMsgDialogInit failed (0x{rc:x8})");
                return;
            }
            try
            {
                while (sceMsgDialogGetStatus() == SCE_COMMON_DIALOG_STATUS_RUNNING && poll()) present();
            }
            finally
            {
                if (sceMsgDialogGetStatus() == SCE_COMMON_DIALOG_STATUS_RUNNING) sceMsgDialogAbort();
                sceMsgDialogTerm();
            }
        }
    }

    public void Dispose()
    {
        lock (queue)
        {
            closed = true;
            while (queue.TryDequeue(out var request)) request.Completion.TrySetCanceled();
            Volatile.Write(ref pending, false);
        }
    }
}
