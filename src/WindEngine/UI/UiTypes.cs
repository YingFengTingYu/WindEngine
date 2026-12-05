namespace WindEngine.UI
{
    public enum UiHitTestMode
    {
        None,
        ChildrenOnly,
        Self,
        SelfAndChildren,
        Opaque
    }

    public enum UiPointerKind
    {
        Mouse,
        Touch,
        Pen
    }

    public enum UiPointerPhase
    {
        Enter,
        Leave,
        Move,
        Down,
        Up,
        Cancel,
        Wheel
    }

    public enum UiPointerButton
    {
        None,
        Primary,
        Secondary,
        Middle,
        XButton1,
        XButton2
    }

    public enum UiCommand
    {
        MoveLeft,
        MoveRight,
        MoveUp,
        MoveDown,
        MoveNext,
        MovePrevious,
        Activate,
        Cancel,
        Back,
        PageUp,
        PageDown,
        PreviousTab,
        NextTab,
        ContextMenu
    }

    public enum UiDirection
    {
        Left,
        Right,
        Up,
        Down,
        Next,
        Previous
    }

    public enum UiHorizontalAlignment
    {
        Left,
        Center,
        Right,
        Stretch,
        Justify
    }

    public enum UiVerticalAlignment
    {
        Top,
        Center,
        Bottom,
        Stretch
    }

    public enum UiOrientation
    {
        Horizontal,
        Vertical
    }

    public enum UiImageStretch
    {
        None,
        Fill,
        Uniform,
        UniformToFill
    }

    public enum UiTextWrapping
    {
        NoWrap,
        Wrap
    }
}
