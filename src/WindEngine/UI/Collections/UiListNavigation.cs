using WindEngine.UI.Input;

namespace WindEngine.UI.Collections;

internal static class UiListNavigation
{
    internal static int Page(float viewport, float extent) =>
        (int)Math.Clamp(Math.Floor((double)viewport / extent), 1, int.MaxValue);

    internal static int Delta(UiCommand command, bool horizontal, int page) => command switch
    {
        UiCommand.MoveUp when !horizontal => -1,
        UiCommand.MoveDown when !horizontal => 1,
        UiCommand.MoveLeft when horizontal => -1,
        UiCommand.MoveRight when horizontal => 1,
        UiCommand.PageUp => -page,
        UiCommand.PageDown => page,
        _ => 0
    };
}

internal readonly record struct UiRowWindow(int First, int Slots)
{
    internal static UiRowWindow Calculate(int count, float height, float offset, float extent)
    {
        if (height <= 0 || count == 0) return default;
        int slots = (int)Math.Min(count, Math.Ceiling((double)height / extent) + 3);
        int first = (int)Math.Clamp(Math.Floor((double)offset / extent) - 1, 0, count - slots);
        return new(first, slots);
    }
}
