using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Controls;

public sealed class UiRadioGroupNode : UiStackPanelNode
{
    private sealed class Option : UiToggleNode
    {
        internal void UpdateCheck(bool value) => base.SetChecked(value, false);
        public override void SetChecked(bool value, bool notify)
        {
            if (Parent is UiRadioGroupNode group)
            {
                if (value) group.Select(this, notify);
            }
            else base.SetChecked(value, notify);
        }
        protected override bool OnActivate(UiInputRouter router)
        {
            SetChecked(true);
            Activated?.Invoke(new UiActionContext(router, this));
            return true;
        }
        protected internal override bool OnPointerEvent(UiInputRouter router, UiPointerEvent e) =>
            !(e.Phase is UiPointerPhase.Down or UiPointerPhase.Up && e.Button != UiPointerButton.Primary) && base.OnPointerEvent(router, e);

        protected override void DrawCheck(DrawingContext g, UiRect box)
        {
            var mark = new UiRect(box.X + box.Width * .3f, box.Y + box.Height * .3f, box.Width * .4f, box.Height * .4f);
            UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(mark), CheckColor);
        }

        public override void OnUnreachable()
        {
            if (Parent == null) UpdateCheck(false);
            base.OnUnreachable();
        }
    }

    private Font font;
    public UiRadioGroupNode() => Layout = new UiLayoutSpec();
    public Font? Font
    {
        get => font;
        set
        {
            font = value;
            foreach (var option in Children.OfType<Option>()) option.Font = value;
        }
    }
    public event Action<UiRadioGroupNode, int>? SelectionChanged;

    public UiToggleNode AddOption(string text)
    {
        var option = Add(new Option { Text = text, Font = Font, Layout = new UiLayoutSpec() });
        if (SelectedIndex < 0) Select(option, true);
        return option;
    }

    public int SelectedIndex
    {
        get
        {
            int index = 0;
            foreach (var option in Children.OfType<Option>())
            {
                if (option.IsChecked) return index;
                index++;
            }
            return -1;
        }
        set
        {
            if (value < 0 || Children.OfType<Option>().ElementAtOrDefault(value) is not { } option)
                throw new ArgumentOutOfRangeException(nameof(value));
            Select(option, true);
        }
    }

    private void Select(Option target, bool notify)
    {
        if (target.IsChecked) return;
        foreach (var option in Children.OfType<Option>()) option.UpdateCheck(option == target);
        if (notify) SelectionChanged?.Invoke(this, SelectedIndex);
    }

    protected internal override bool OnCommand(UiInputRouter router, UiCommand command)
    {
        int direction = command switch
        {
            UiCommand.MoveLeft or UiCommand.MoveUp => -1,
            UiCommand.MoveRight or UiCommand.MoveDown => 1,
            _ => 0
        };
        if (direction == 0 || router.FocusedNode is not Option current || current.Parent != this)
            return base.OnCommand(router, command);
        var options = Children.OfType<Option>().Where(router.CanFocus).ToArray();
        if (options.Length == 0) return false;
        int next = (Array.IndexOf(options, current) + direction + options.Length) % options.Length;
        router.SetFocus(options[next]);
        Select(options[next], true);
        return true;
    }
}
