using System;
using System.Threading.Tasks;

public static class TaskCacheCases
{
    public static void CompletedTask()
    {
        if (!Task.CompletedTask.IsCompleted || !ReferenceEquals(Task.CompletedTask, Task.CompletedTask))
            throw new InvalidOperationException("Completed task cache identity.");
    }

    public static void FromResult()
    {
        var task = Task.FromResult(3);
        if (task.Result != 3 || !ReferenceEquals(task, Task.FromResult(3)))
            throw new InvalidOperationException("Integer task cache identity.");
    }

    public static void TypedFromResult()
    {
        var task = Task.FromResult<GuestResult>(null);
        if (task.Result != null || !ReferenceEquals(task, Task.FromResult<GuestResult>(null)))
            throw new InvalidOperationException("Guest task cache identity.");
    }

    private sealed class GuestResult;
}
