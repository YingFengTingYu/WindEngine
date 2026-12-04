using System.ComponentModel;

namespace WindEngine.Mod;

/// <summary>Completion adapters emitted by the gameplay weaver.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ModResultHooks
{
    public static Task<T> AfterTask<T>(Task<T> task, string key, object? target, object?[] arguments)
    {
        if (task is null || task.IsFaulted || task.IsCanceled || Bypass(task.IsCompleted, key)) return task!;
        return Complete().Unwrap();

        async Task<Task<T>> Complete()
        {
            T value;
            // Keep the original task's full exception list and cancellation token.
            try { value = await task; }
            catch { return task; }
            if (ModDispatch.HasHook(key) && ModDispatch.TryInvoke(key, target, arguments, (_, _) => value, out var result))
                return Task.FromResult(ModDispatch.ReadResult<T>(result, key));
            return task;
        }
    }

    public static Task AfterTask(Task task, string key, object? target, object?[] arguments)
    {
        if (task is null || task.IsFaulted || task.IsCanceled || Bypass(task.IsCompleted, key)) return task!;
        return Complete().Unwrap();

        async Task<Task> Complete()
        {
            try { await task; }
            catch { return task; }
            if (ModDispatch.HasHook(key))
                ModDispatch.TryInvoke(key, target, arguments, static (_, _) => null, out _);
            return task;
        }
    }

    public static ValueTask<T> AfterValueTask<T>(ValueTask<T> task, string key, object? target, object?[] arguments) =>
        Bypass(task.IsCompleted, key) ? task : new(AfterTask(task.AsTask(), key, target, arguments));

    public static ValueTask AfterValueTask(ValueTask task, string key, object? target, object?[] arguments) =>
        Bypass(task.IsCompleted, key) ? task : new(AfterTask(task.AsTask(), key, target, arguments));

    // A game API called from this same hook must bypass it even if its task completes on a later frame.
    private static bool Bypass(bool completed, string key) =>
        ModDispatch.IsExecuting(key) || (completed && !ModDispatch.HasHook(key));
}
