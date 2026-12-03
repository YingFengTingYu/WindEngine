using WindEngine.Mod;

public static class QuestRewards
{
    [ModCallback("dependency-dispatch")]
    public static int Award(int completedQuests) => SettleRewards(completedQuests).GetAwaiter().GetResult();

    private static async Task<int> SettleRewards(int completedQuests)
    {
        var rewards = new List<int> { 7, 11, 17, 29 };
        int earned = rewards.Take(completedQuests).Sum();
        await Task.Yield();
        int bonus = completedQuests == rewards.Count ? ReadReward(rewards, 0) + 3 : 0;
        return await Task.FromResult(earned + bonus);
    }

    private static T ReadReward<T>(List<T> rewards, int index) => rewards[index];
}
