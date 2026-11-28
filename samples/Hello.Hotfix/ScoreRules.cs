using ILRuntime.Runtime;

namespace Hello.Hotfix;

[ILRuntimePatch]
public static class ScoreRules
{
    public static int Calculate(int baseScore)
    {
#if HELLO_HOTFIX_UPDATED_RULES
        return baseScore + 3;
#else
        return baseScore + 1;
#endif
    }
}
