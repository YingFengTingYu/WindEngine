namespace WindEngine.UI.Geometry
{
    public readonly record struct UiPoint(float X, float Y)
    {
        public static UiPoint Zero { get; } = new(0f, 0f);
    }

    public readonly record struct UiSize(float Width, float Height)
    {
        public static UiSize Zero { get; } = new(0f, 0f);
    }

    public readonly record struct UiThickness(float Left, float Top, float Right, float Bottom)
    {
        public UiThickness(float uniform) : this(uniform, uniform, uniform, uniform)
        {
        }

        public UiThickness(float horizontal, float vertical) : this(horizontal, vertical, horizontal, vertical)
        {
        }

        public static UiThickness Zero { get; } = new(0f, 0f, 0f, 0f);
        public float Horizontal => Left + Right;
        public float Vertical => Top + Bottom;
    }

    public readonly record struct UiRect(float X, float Y, float Width, float Height)
    {
        public static UiRect Empty { get; } = new(0f, 0f, 0f, 0f);
        public float Left => X;
        public float Top => Y;
        public float Right => X + Width;
        public float Bottom => Y + Height;
        public UiPoint Center => new(X + (Width * 0.5f), Y + (Height * 0.5f));

        public bool Contains(UiPoint point)
        {
            return point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;
        }

        public UiRect Deflate(UiThickness thickness)
        {
            return new UiRect(X + thickness.Left, Y + thickness.Top, System.Math.Max(0f, Width - thickness.Horizontal), System.Math.Max(0f, Height - thickness.Vertical));
        }

        public UiRect Offset(float OX, float OY)
        {
            return new(X + OX, Y + OY, Width, Height);
        }

        public Rect ToRect()
        {
            return new Rect((int)X, (int)Y, (int)Width, (int)Height);
        }

        internal FRect ToFRect() => new(X, Y, Width, Height);
    }
}
