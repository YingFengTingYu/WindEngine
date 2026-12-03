using System.Diagnostics;
using WindEngine.Mod;

public static class FrameAwards
{
    private static TaskCompletionSource<int>? nextAward;
    private static Task? awarding;
    private static PendingQuest? pendingQuest;

    [ModCallback("frame.award")]
    public static void OnUpdate(int operation, int points)
    {
        if (operation != 2)
        {
            if (nextAward != null)
            {
                throw new InvalidOperationException("The preceding frame left an award pending.");
            }

            nextAward = new TaskCompletionSource<int>(operation == 0 ? TaskCreationOptions.None : TaskCreationOptions.RunContinuationsAsynchronously);
            awarding = AwardWhenReady(nextAward.Task);
            if (awarding.IsCompleted)
            {
                throw new InvalidOperationException("The award must wait for a later frame.");
            }
            return;
        }

        if (nextAward is { } source)
        {
            nextAward = null;
            source.SetResult(points);
            bool expectedInline = source.Task.CreationOptions == TaskCreationOptions.None;
            if (awarding!.IsCompletedSuccessfully != expectedInline)
            {
                throw new InvalidOperationException("The award resumed at the wrong point in the frame.");
            }
            awarding = null;
        }
    }

    private static async Task AwardWhenReady(Task<int> ready)
    {
        int points = await ready.ConfigureAwait(false);
        var frame = new StackFrame(true);
        ModApi.Call("credit", points, frame.GetFileName(), frame.GetFileLineNumber());
    }

    [ModCallback("frame.quest")]
    public static void OnQuestEvent(int operation, int entity, int points)
    {
        if ((QuestEvent)operation == QuestEvent.Begin)
        {
            if (pendingQuest != null)
            {
                throw new InvalidOperationException("The preceding quest is still pending.");
            }

            var quest = new PendingQuest(entity);
            pendingQuest = quest;
            Task awardingQuest = AwardQuestWhenReady(quest);
            if (awardingQuest.IsCompleted)
            {
                awardingQuest.GetAwaiter().GetResult();
                throw new InvalidOperationException("The quest reward must wait for a later frame.");
            }
            return;
        }

        if (pendingQuest is not { } current || current.Entity != entity)
        {
            return;
        }

        pendingQuest = null;
        if ((QuestEvent)operation == QuestEvent.Remove)
        {
            current.Lifetime.Cancel();
        }
        else
        {
            current.Reward.SetResult(points);
        }
    }

    private static async Task AwardQuestWhenReady(PendingQuest quest)
    {
        var token = quest.Lifetime.Token;
        int points;
        try
        {
            using var lifetime = quest.Lifetime;
            using var registration = token.Register(() => quest.Reward.SetCanceled(token));
            points = await quest.Reward.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (error.CancellationToken == token && token.IsCancellationRequested)
        {
            var canceledFrame = new StackFrame(true);
            ModApi.Call("cancelQuest", quest.Entity, canceledFrame.GetFileName(), canceledFrame.GetFileLineNumber());
            return;
        }

        var frame = new StackFrame(true);
        ModApi.Call("creditQuest", quest.Entity, points, frame.GetFileName(), frame.GetFileLineNumber());
    }

    private enum QuestEvent
    {
        Begin,
        Remove,
        Complete
    }

    private sealed class PendingQuest(int entity)
    {
        public int Entity { get; } = entity;
        public CancellationTokenSource Lifetime { get; } = new();
        public TaskCompletionSource<int> Reward { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
