using WindEngine.Fonts;
using WindEngine.UI.Collections;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;

namespace WindEngine.UI.Controls;

public class UiComboBoxNode : UiButtonNode
{
    private string[] options = [];
    private int selected = -1;
    private string placeholder = "";
    private UiNode list;
    protected IReadOnlyList<string> Options => options;
    private UiPopupLayerNode openLayer;

    public UiComboBoxNode()
    {
        Layout = new UiLayoutSpec { MinWidth = 64, MinHeight = 28 };
        UpdateLabel();
    }

    public UiPopupLayerNode PopupLayer { get; set; }
    public int MaxVisibleItems { get; set; } = 8;
    public bool IsOpen => openLayer != null && openLayer.TopModal == list;
    public string Placeholder { get => placeholder; set { placeholder = value ?? ""; UpdateLabel(); } }
    public int SelectedIndex
    {
        get => selected;
        set
        {
            if (value < -1 || value >= options.Length) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == selected) return;
            selected = value;
            UpdateLabel();
            SelectionChanged?.Invoke(this, selected);
        }
    }
    public string SelectedText => selected < 0 ? null : options[selected];
    public event Action<UiComboBoxNode, int> SelectionChanged;

    public void SetItems(IEnumerable<string> items, int selectedIndex = -1)
    {
        ArgumentNullException.ThrowIfNull(items);
        string[] next = items.Select(x => x ?? "").ToArray();
        if (selectedIndex < -1 || selectedIndex >= next.Length) throw new ArgumentOutOfRangeException(nameof(selectedIndex));
        Close();
        bool changed = selected != selectedIndex || SelectedText != (selectedIndex < 0 ? null : next[selectedIndex]);
        options = next;
        selected = selectedIndex;
        UpdateLabel();
        if (changed) SelectionChanged?.Invoke(this, selected);
    }

    public bool Open(UiInputRouter router)
    {
        if (IsOpen || options.Length == 0 || !router.CanFocus(this)) return false;
        var layer = PopupLayer ?? UiPopupLayerNode.Find(router, this);
        if (layer == null) return false;
        UiNode menu = CreatePopup(out UiSize size);
        layer.Close();
        router.SetFocus(this, false);
        layer.Show(router, this, menu, size);
        list = menu;
        openLayer = layer;
        layer.ModalPopped += OnPopped;
        if (menu is UiListNode items) items.BringIntoView(menu.Navigation.DefaultFocus);
        return true;
    }

    protected virtual UiNode CreatePopup(out UiSize size)
    {
        var menu = new UiListNode { FillColor = NormalColor, BounceEnabled = false };
        float widest = 0;
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            var item = menu.AddItem(new UiMenuButtonNode { Text = options[i], Font = Font,
                Layout = new UiLayoutSpec { Height = UiListNode.ItemHeight } });
            widest = Math.Max(widest, item.MeasureTextWidth());
            item.Activated = _ => { Close(); SelectedIndex = index; };
        }
        menu.Navigation.DefaultFocus = menu.Items[Math.Max(0, selected)];
        float width = Math.Max(Bounds.Width, widest + 24);
        size = new(Math.Max(1, width), UiListNode.ItemHeight * Math.Min(options.Length, Math.Max(1, MaxVisibleItems)));
        return menu;
    }

    public void Close() { if (IsOpen) openLayer.Close(); }
    private void OnPopped(UiModalLayerNode layer, UiNode content)
    {
        if (content != list) return;
        layer.ModalPopped -= OnPopped;
        openLayer = null;
        list = null;
    }
    private void UpdateLabel()
    {
        Text = (SelectedText ?? Placeholder) + " ▾";
        NotifyAccessibilityChanged();
        InvalidateMeasure();
    }
    public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
        new(string.IsNullOrEmpty(AccessibleName) ? Placeholder : AccessibleName, AccessibilityRole.Button, SelectedText, AccessibleDescription);
    protected override bool OnActivate(UiInputRouter router) => Open(router);
    protected internal override bool OnPointerEvent(UiInputRouter router, UiPointerEvent e) =>
        !(e.Phase is UiPointerPhase.Down or UiPointerPhase.Up && e.Button != UiPointerButton.Primary) && base.OnPointerEvent(router, e);
    protected override void OnHiddenFromTree() { Close(); base.OnHiddenFromTree(); }
    public override void OnUnreachable() { Close(); base.OnUnreachable(); }
}
