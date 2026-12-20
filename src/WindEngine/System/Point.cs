#nullable enable annotations
using System;

namespace WindEngine
{
    public struct Point : IEquatable<Point>
    {
        public int X;
        public int Y;
        public Point(int x, int y)
        {
            this.X = x;
            this.Y = y;
        }

        public Point(Point point)
        {
            this.X = point.X;
            this.Y = point.Y;
        }

        public static bool operator ==(Point left, Point right)
        {
            return left.X == right.X && left.Y == right.Y;
        }

        public static bool operator !=(Point left, Point right)
        {
            return left.X != right.X || left.Y != right.Y;
        }

        public readonly bool Equals(Point other)
        {
            return this.X == other.X && this.Y == other.Y;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is Point other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(this.X, this.Y);
        }

        public override readonly string ToString()
        {
            return $"{{X:{this.X} Y:{this.Y}}}";
        }

        public static Point operator +(Point left, Point right)
        {
            return new Point(left.X + right.X, left.Y + right.Y);
        }

        public static Point operator -(Point left, Point right)
        {
            return new Point(left.X - right.X, left.Y - right.Y);
        }

        public static Point operator *(Point left, Point right)
        {
            return new Point(left.X * right.X, left.Y * right.Y);
        }

        public static Point operator /(Point left, Point right)
        {
            return new Point(left.X / right.X, left.Y / right.Y);
        }

        public static Point operator *(Point point, int scale)
        {
            return new Point(point.X * scale, point.Y * scale);
        }

        public static Point operator *(int scale, Point point)
        {
            return new Point(point.X * scale, point.Y * scale);
        }

        public static Point operator /(Point point, int scale)
        {
            return new Point(point.X / scale, point.Y / scale);
        }
    }

    public struct FPoint : IEquatable<FPoint>
    {
        public double X;
        public double Y;
        public FPoint(double x, double y)
        {
            this.X = x;
            this.Y = y;
        }

        public FPoint(FPoint point)
        {
            this.X = point.X;
            this.Y = point.Y;
        }

        public static bool operator ==(FPoint left, FPoint right)
        {
            return left.X == right.X && left.Y == right.Y;
        }

        public static bool operator !=(FPoint left, FPoint right)
        {
            return left.X != right.X || left.Y != right.Y;
        }

        public readonly bool Equals(FPoint other)
        {
            return this.X == other.X && this.Y == other.Y;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is FPoint other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(this.X, this.Y);
        }

        public override readonly string ToString()
        {
            return $"{{X:{this.X} Y:{this.Y}}}";
        }

        public static FPoint operator +(FPoint left, FPoint right)
        {
            return new FPoint(left.X + right.X, left.Y + right.Y);
        }

        public static FPoint operator -(FPoint left, FPoint right)
        {
            return new FPoint(left.X - right.X, left.Y - right.Y);
        }

        public static FPoint operator *(FPoint left, FPoint right)
        {
            return new FPoint(left.X * right.X, left.Y * right.Y);
        }

        public static FPoint operator /(FPoint left, FPoint right)
        {
            return new FPoint(left.X / right.X, left.Y / right.Y);
        }

        public static FPoint operator *(FPoint point, double scale)
        {
            return new FPoint(point.X * scale, point.Y * scale);
        }

        public static FPoint operator *(double scale, FPoint point)
        {
            return new FPoint(point.X * scale, point.Y * scale);
        }

        public static FPoint operator /(FPoint point, double scale)
        {
            return new FPoint(point.X / scale, point.Y / scale);
        }
    }
}
