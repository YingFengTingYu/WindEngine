#nullable enable annotations
using System;

namespace WindEngine
{
    public struct Rect : IEquatable<Rect>
    {
        public static readonly Rect Empty = new(0, 0, 0, 0);
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public Rect(int x, int y, int width, int height)
        {
            this.X = x;
            this.Y = y;
            this.Width = width;
            this.Height = height;
        }

        public Rect(Rect rect)
        {
            this.X = rect.X;
            this.Y = rect.Y;
            this.Width = rect.Width;
            this.Height = rect.Height;
        }

        public readonly bool IsEmpty()
        {
            return this.Width <= 0 || this.Height <= 0;
        }

        public readonly bool Intersects(Rect rect)
        {
            if (IsEmpty() || rect.IsEmpty())
            {
                return false;
            }

            return !(rect.X + rect.Width <= this.X || rect.Y + rect.Height <= this.Y || rect.X >= this.X + this.Width || rect.Y >= this.Y + this.Height);
        }

        public readonly Rect Intersection(Rect rect)
        {
            if (IsEmpty() || rect.IsEmpty())
            {
                return Empty;
            }

            int x1 = Math.Max(this.X, rect.X);
            int x2 = Math.Min(this.X + this.Width, rect.X + rect.Width);
            int y1 = Math.Max(this.Y, rect.Y);
            int y2 = Math.Min(this.Y + this.Height, rect.Y + rect.Height);
            if (x2 - x1 <= 0 || y2 - y1 <= 0)
            {
                return Empty;
            }

            return new Rect(x1, y1, x2 - x1, y2 - y1);
        }

        public readonly Rect Union(Rect rect)
        {
            int x1 = Math.Min(this.X, rect.X);
            int x2 = Math.Max(this.X + this.Width, rect.X + rect.Width);
            int y1 = Math.Min(this.Y, rect.Y);
            int y2 = Math.Max(this.Y + this.Height, rect.Y + rect.Height);
            return new Rect(x1, y1, x2 - x1, y2 - y1);
        }

        public readonly bool Contains(int x, int y)
        {
            return x >= this.X && x < this.X + this.Width && y >= this.Y && y < this.Y + this.Height;
        }

        public readonly bool Contains(Point point)
        {
            return point.X >= this.X && point.X < this.X + this.Width && point.Y >= this.Y && point.Y < this.Y + this.Height;
        }

        public void Offset(int x, int y)
        {
            this.X += x;
            this.Y += y;
        }

        public void Offset(Point point)
        {
            this.X += point.X;
            this.Y += point.Y;
        }

        public Rect Inflate(int x, int y)
        {
            this.X -= x;
            this.Width += x * 2;
            this.Y -= y;
            this.Height += y * 2;
            return this;
        }

        public static bool operator ==(Rect left, Rect right)
        {
            return left.X == right.X && left.Y == right.Y && left.Width == right.Width && left.Height == right.Height;
        }

        public static bool operator !=(Rect left, Rect right)
        {
            return left.X != right.X || left.Y != right.Y || left.Width != right.Width || left.Height != right.Height;
        }

        public readonly bool Equals(Rect other)
        {
            return this.X == other.X && this.Y == other.Y && this.Width == other.Width && this.Height == other.Height;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is Rect other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(this.X, this.Y, this.Width, this.Height);
        }

        public override readonly string ToString()
        {
            return $"{{X:{this.X} Y:{this.Y} Width:{this.Width} Height:{this.Height}}}";
        }
    }

    public struct FRect : IEquatable<FRect>
    {
        public static readonly FRect Empty = new(0.0, 0.0, 0.0, 0.0);
        public double X;
        public double Y;
        public double Width;
        public double Height;
        public FRect(double x, double y, double width, double height)
        {
            this.X = x;
            this.Y = y;
            this.Width = width;
            this.Height = height;
        }

        public static implicit operator FRect(Rect rect)
        {
            return new FRect(rect.X, rect.Y, rect.Width, rect.Height);
        }

        public FRect(FRect rect)
        {
            this.X = rect.X;
            this.Y = rect.Y;
            this.Width = rect.Width;
            this.Height = rect.Height;
        }

        public readonly bool IsEmpty()
        {
            return this.Width <= 0.0 || this.Height <= 0.0;
        }

        public readonly bool Intersects(FRect rect)
        {
            if (IsEmpty() || rect.IsEmpty())
            {
                return false;
            }

            return !(rect.X + rect.Width <= this.X || rect.Y + rect.Height <= this.Y || rect.X >= this.X + this.Width || rect.Y >= this.Y + this.Height);
        }

        public readonly FRect Intersection(FRect rect)
        {
            if (IsEmpty() || rect.IsEmpty())
            {
                return Empty;
            }

            double x1 = Math.Max(this.X, rect.X);
            double x2 = Math.Min(this.X + this.Width, rect.X + rect.Width);
            double y1 = Math.Max(this.Y, rect.Y);
            double y2 = Math.Min(this.Y + this.Height, rect.Y + rect.Height);
            if (x2 - x1 <= 0.0 || y2 - y1 <= 0.0)
            {
                return Empty;
            }

            return new FRect(x1, y1, x2 - x1, y2 - y1);
        }

        public readonly FRect Union(FRect rect)
        {
            double x1 = Math.Min(this.X, rect.X);
            double x2 = Math.Max(this.X + this.Width, rect.X + rect.Width);
            double y1 = Math.Min(this.Y, rect.Y);
            double y2 = Math.Max(this.Y + this.Height, rect.Y + rect.Height);
            return new FRect(x1, y1, x2 - x1, y2 - y1);
        }

        public readonly bool Contains(double x, double y)
        {
            return x >= this.X && x < this.X + this.Width && y >= this.Y && y < this.Y + this.Height;
        }

        public readonly bool Contains(FPoint point)
        {
            return point.X >= this.X && point.X < this.X + this.Width && point.Y >= this.Y && point.Y < this.Y + this.Height;
        }

        public void Offset(double x, double y)
        {
            this.X += x;
            this.Y += y;
        }

        public void Offset(FPoint point)
        {
            this.X += point.X;
            this.Y += point.Y;
        }

        public FRect Inflate(double x, double y)
        {
            this.X -= x;
            this.Width += x * 2.0;
            this.Y -= y;
            this.Height += y * 2.0;
            return this;
        }

        public static bool operator ==(FRect left, FRect right)
        {
            return left.X == right.X && left.Y == right.Y && left.Width == right.Width && left.Height == right.Height;
        }

        public static bool operator !=(FRect left, FRect right)
        {
            return left.X != right.X || left.Y != right.Y || left.Width != right.Width || left.Height != right.Height;
        }

        public readonly bool Equals(FRect other)
        {
            return this.X == other.X && this.Y == other.Y && this.Width == other.Width && this.Height == other.Height;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is FRect other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(this.X, this.Y, this.Width, this.Height);
        }

        public override readonly string ToString()
        {
            return $"{{X:{this.X} Y:{this.Y} Width:{this.Width} Height:{this.Height}}}";
        }
    }
}
