namespace WindEngine.UI;

public class UiComboBoxNode : UiButtonNode
{
    private string[] options = [];
    private int selected = -1;
    private string placeholder = "";
    private UiListNode list;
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
        var layer = PopupLayer ?? router.RootNode.EnumerateDepthFirst().OfType<UiPopupLayerNode>().FirstOrDefault(x => x.Visible && x.Enabled);
        if (layer == null) return false;
        var menu = new UiListNode { FillColor = NormalColor, BounceEnabled = false };
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            var item = menu.AddItem(new UiMenuButtonNode { Text = options[i], Font = Font,
                Layout = new UiLayoutSpec { Height = UiListNode.ItemHeight } });
            item.Activated = _ => { Close(); SelectedIndex = index; };
        }
        menu.Navigation.DefaultFocus = menu.Items[Math.Max(0, selected)];
        float width = Math.Max(Bounds.Width, options.Max(x => Font?.StringWidth(x) ?? 0) + 24);
        router.SetFocus(this, false);
        layer.Show(router, this, menu, new(Math.Max(1, width), UiListNode.ItemHeight * Math.Min(options.Length, Math.Max(1, MaxVisibleItems))));
        list = menu;
        openLayer = layer;
        layer.ModalPopped += OnPopped;
        menu.BringIntoView(menu.Navigation.DefaultFocus);
        return true;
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
