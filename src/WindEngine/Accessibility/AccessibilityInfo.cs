#nullable enable annotations
namespace WindEngine
{
    public enum AccessibilityRole
    {
        None,
        Button,
        Toggle,
        Slider,
        TextInput,
        Dialog,
        Item,
        ProgressBar,
        Text,
        Link
    }

    /// <summary>与平台无关的控件语义；自绘列表可返回当前子项，供叙述及后续系统无障碍桥接使用。</summary>
    public readonly record struct AccessibilityInfo(string Name, AccessibilityRole Role = AccessibilityRole.None, string? Value = null, string? Description = null, bool? Checked = null, bool Password = false, string? Details = null);
    public interface IAccessibleNode
    {
        AccessibilityInfo GetAccessibilityInfo();
    }
}
