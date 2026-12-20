using WindEngine.Input;
using System.Globalization;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Controls;

public sealed class UiNumericInputNode : UiPanelNode
{
    private sealed class NumberEditor(UiNumericInputNode owner) : UiTextInputNode
    {
        protected internal override bool OnKeyDown(UiInputRouter router, KeyCode key)
        {
            if (!IsComposing && key is KeyCode.Up or KeyCode.Down)
            {
                owner.StepBy(key == KeyCode.Up ? 1 : -1);
                return true;
            }
            if (!IsComposing && key == KeyCode.Escape && Text != owner.FormatValue())
            {
                owner.ShowValue();
                return true;
            }
            return base.OnKeyDown(router, key);
        }
    }

    private decimal minimum, maximum = 100, value, step = 1;
    private NumberFormatInfo numberFormat;
    public UiTextInputNode Editor { get; }
    public UiButtonNode IncreaseButton { get; }
    public UiButtonNode DecreaseButton { get; }
    public decimal Minimum { get => minimum; set => SetRange(value, maximum); }
    public decimal Maximum { get => maximum; set => SetRange(minimum, value); }
    public decimal Value { get => value; set => Accept(value); }
    public decimal Step
    {
        get => step;
        set => step = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    public Font? Font
    {
        get => Editor.Font;
        set => Editor.Font = DecreaseButton.Font = IncreaseButton.Font = value;
    }
    public NumberFormatInfo NumberFormat
    {
        get => numberFormat ?? Services?.Localization?.NumberFormat ?? NumberFormatInfo.CurrentInfo;
        set { numberFormat = value; ShowValue(); }
    }
    public event Action<UiNumericInputNode, decimal>? ValueChanged;

    public UiNumericInputNode()
    {
        Layout = UiLayoutSpec.Size(160, 32);
        Editor = Add(new NumberEditor(this) { KeyboardType = TextKeyboardType.Decimal });
        DecreaseButton = Add(new UiMenuButtonNode { Text = "−", Activated = _ => StepBy(-1) });
        IncreaseButton = Add(new UiMenuButtonNode { Text = "+", Activated = _ => StepBy(1) });
        Editor.Submitted += (_, _) => Commit();
        Editor.FocusChanged += (_, focused) => { if (!focused) Commit(); };
        ShowValue();
    }

    public void SetRange(decimal min, decimal max)
    {
        if (min > max) throw new ArgumentOutOfRangeException(nameof(max));
        minimum = min;
        maximum = max;
        Accept(value);
    }

    private string FormatValue() => value.ToString(NumberFormat);
    private void ShowValue() => Editor.SetText(FormatValue(), false);
    private bool TryRead(out decimal result) => decimal.TryParse(Editor.Text,
        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
        NumberFormat, out result);

    public bool Commit()
    {
        bool valid = TryRead(out decimal draft);
        Accept(valid ? draft : value);
        return valid;
    }

    public void StepBy(int direction)
    {
        if (direction == 0) return;
        decimal start = TryRead(out decimal draft) ? Math.Clamp(draft, minimum, maximum) : value;
        decimal next;
        try { next = direction > 0 ? start + step : start - step; }
        catch (OverflowException) { next = direction > 0 ? maximum : minimum; }
        Accept(next);
    }

    private void Accept(decimal next)
    {
        next = Math.Clamp(next, minimum, maximum);
        bool changed = next != value;
        value = next;
        ShowValue();
        if (!changed) return;
        NotifyAccessibilityChanged();
        ValueChanged?.Invoke(this, value);
    }

    protected override void ArrangeChildren()
    {
        float side = Math.Min(Bounds.Height, Bounds.Width / 3);
        float field = Bounds.Width - 2 * side;
        Editor.Arrange(new(0, 0, field, Bounds.Height));
        DecreaseButton.Arrange(new(field, 0, side, Bounds.Height));
        IncreaseButton.Arrange(new(field + side, 0, side, Bounds.Height));
    }
}
