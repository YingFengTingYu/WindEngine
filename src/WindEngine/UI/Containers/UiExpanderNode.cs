using WindEngine.Graphics.Drawing;
using System;
using WindEngine.Fonts;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Containers;

/// <summary>A disclosure header and a vertical content panel. Add collapsible children to Content.</summary>
public sealed class UiExpanderNode : UiStackPanelNode
{
    public UiExpanderNode()
    {
        Layout = new UiLayoutSpec { AnchorMax = new(1, 0), HorizontalAlignment = UiHorizontalAlignment.Stretch };
        Orientation = UiOrientation.Vertical;
        HorizontalContentAlignment = UiHorizontalAlignment.Stretch;
        Header = Add(new DisclosureButton(this)
        {
            Layout = new UiLayoutSpec { MinHeight = 24, MinWidth = 20, HorizontalAlignment = UiHorizontalAlignment.Stretch },
        });
        Content = Add(new UiStackPanelNode
        {
            Layout = new UiLayoutSpec(),
            Orientation = UiOrientation.Vertical,
            HorizontalContentAlignment = UiHorizontalAlignment.Stretch
        });
    }

    public UiButtonNode Header { get; }
    public UiStackPanelNode Content { get; }

    public string Title
    {
        get => Header.Text;
        set
        {
            if (Title == (value ?? "")) return;
            Header.Text = value;
            Header.InvalidateMeasure();
            Header.NotifyAccessibilityChanged();
        }
    }

    public Font Font
    {
        get => Header.Font;
        set
        {
            if (Header.Font == value) return;
            Header.Font = value;
            Header.InvalidateMeasure();
        }
    }

    public bool IsExpanded
    {
        get => Content.Visible;
        set
        {
            if (IsExpanded == value) return;
            Content.Visible = value;
            Header.InvalidateVisual();
            Header.NotifyAccessibilityChanged();
            ExpandedChanged?.Invoke(this, value);
        }
    }

    public Action<UiExpanderNode, bool> ExpandedChanged { get; set; }

    private sealed class DisclosureButton(UiExpanderNode owner) : UiButtonNode
    {
        public override AccessibilityInfo GetAccessibilityInfo() => AccessibilityInfoProvider?.Invoke() ??
            new(string.IsNullOrEmpty(AccessibleName) ? Text : AccessibleName, AccessibilityRole.Toggle,
                Description: AccessibleDescription, Checked: owner.IsExpanded);

        protected override bool OnActivate(UiInputRouter inputRouter)
        {
            owner.IsExpanded = !owner.IsExpanded;
            Activated?.Invoke(new UiActionContext(inputRouter, this));
            return true;
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            if (e.Phase is UiPointerPhase.Down or UiPointerPhase.Up && e.Button != UiPointerButton.Primary) return false;
            return base.OnPointerEvent(inputRouter, e);
        }

        protected override void DrawSelf(DrawingContext g)
        {
            base.DrawSelf(g);
            if (Bounds.Width < 16 || Bounds.Height < 10) return;
            float centerY = Bounds.Height * 0.5f;
            UiPoint first, middle, last;
            if (owner.IsExpanded)
            {
                first = new(4, centerY - 2);
                middle = new(8, centerY + 2);
                last = new(12, centerY - 2);
            }
            else
            {
                first = new(6, centerY - 4);
                middle = new(10, centerY);
                last = new(6, centerY + 4);
            }
            first = LocalToAbsolute(first);
            middle = LocalToAbsolute(middle);
            last = LocalToAbsolute(last);
            g.SetColor(TextColor);
            g.DrawLine((int)first.X, (int)first.Y, (int)middle.X, (int)middle.Y);
            g.DrawLine((int)middle.X, (int)middle.Y, (int)last.X, (int)last.Y);
        }
    }
}
